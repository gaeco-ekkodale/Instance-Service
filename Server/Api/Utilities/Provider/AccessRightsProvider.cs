// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Contracts;
using Gaeco.Access.Projection;
using Gaeco.Access.Projection.Entities;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Enums;
using Gaeco.Instance.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Gaeco.Instance.Api.Utilities.Provider;

/// <summary>
/// The access rights, read from the access projection (<c>Gaeco.Access.Projection</c>) in this
/// service's database. The rights stay per user group, as <see cref="IAccessRightHelper"/> decides on
/// them group by group.
/// </summary>
/// <remarks>
/// Rights on a deactivated classification (see <c>InstanceDeactivationHandler</c>) are left out:
/// every read and write of the API decides on these rights, so the instances of such a
/// classification are neither visible nor writable until it is reactivated.
/// <para/>
/// A large use case has hundreds of thousands of rights (IFC: 243,000, one per classification and
/// property; the projection holds them in one row per group and classification). A request reads the
/// rights of the classifications it is about, or works out the <see cref="Accessibility"/> per
/// classification while streaming the rows, rather than holding them all.
/// </remarks>
public interface IAccessRightsProvider
{
    /// <summary>
    /// The rights of the given user groups in a use case, one per group, classification and property.
    /// </summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="userGroupIds">The Keycloak ids of the caller's user groups.</param>
    /// <param name="ct">A cancellation token.</param>
    Task<IReadOnlyList<AccessRight>> GetAccessRightsAsync(Guid useCaseId, IEnumerable<string> userGroupIds, CancellationToken ct = default);

    /// <summary>
    /// The rights of the given user groups in a use case on some classifications, one per group,
    /// classification and property.
    /// </summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="userGroupIds">The Keycloak ids of the caller's user groups.</param>
    /// <param name="classificationIds">The classifications.</param>
    /// <param name="ct">A cancellation token.</param>
    Task<IReadOnlyList<AccessRight>> GetAccessRightsAsync(
        Guid useCaseId, IEnumerable<string> userGroupIds, IReadOnlyCollection<string> classificationIds, CancellationToken ct = default);

    /// <summary>
    /// The <see cref="Accessibility"/> the rights of the given user groups give on each classification
    /// they have a right on in the use case.
    /// </summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="userGroupIds">The Keycloak ids of the caller's user groups.</param>
    /// <param name="ct">A cancellation token.</param>
    Task<IReadOnlyDictionary<string, Accessibility>> GetAccessibilitiesAsync(
        Guid useCaseId, IEnumerable<string> userGroupIds, CancellationToken ct = default);

    /// <summary>
    /// The <see cref="Accessibility"/> the rights of every user group give on each classification with
    /// a right in the use case.
    /// </summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="ct">A cancellation token.</param>
    Task<IReadOnlyDictionary<string, Accessibility>> GetUseCaseAccessibilitiesAsync(Guid useCaseId, CancellationToken ct = default);
}

/// <inheritdoc/>
public class AccessRightsProvider(IAccessQueries queries, InstanceServiceDbContext context) : IAccessRightsProvider
{
    /// <summary>The rights rows (one per use case, group and classification) on classifications that are not deactivated.</summary>
    private IQueryable<ProjectedClassificationRights> Rights => queries.ClassificationRights
        .Where(r => !context.DeactivatedClassifications.Any(d => d.Identifier == r.ClassificationIdentifier));

    // Scoped: a request asks once per service it passes, and the answer stays the same for it. Keyed
    // by use case, the sorted groups and the sorted classifications.
    private readonly Dictionary<string, IReadOnlyList<AccessRight>> _read = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyDictionary<string, Accessibility>> _accessibilities = new(StringComparer.Ordinal);

    // One string per identifier among the rights read in this scope.
    private readonly Dictionary<string, string> _identifiers = new(StringComparer.Ordinal);

    /// <inheritdoc/>
    public async Task<IReadOnlyList<AccessRight>> GetAccessRightsAsync(Guid useCaseId, IEnumerable<string> userGroupIds, CancellationToken ct = default)
    {
        var groups = GroupsOf(userGroupIds);
        if (groups.Count == 0)
            return [];

        var key = $"{useCaseId}:{string.Join(',', groups)}";
        if (_read.TryGetValue(key, out var read))
            return read;

        return _read[key] = await ReadAsync(Rights.Where(r => r.UseCaseId == useCaseId && groups.Contains(r.UserGroupId)), ct);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<AccessRight>> GetAccessRightsAsync(
        Guid useCaseId, IEnumerable<string> userGroupIds, IReadOnlyCollection<string> classificationIds, CancellationToken ct = default)
    {
        var groups = GroupsOf(userGroupIds);
        var classifications = classificationIds
            .Where(id => !string.IsNullOrEmpty(id))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();
        if (groups.Count == 0 || classifications.Count == 0)
            return [];

        // Taken from the rights on every classification if this request has read them already.
        var groupsKey = $"{useCaseId}:{string.Join(',', groups)}";
        if (_read.TryGetValue(groupsKey, out var all))
        {
            var wanted = classifications.ToHashSet(StringComparer.Ordinal);
            return all.Where(r => wanted.Contains(r.ClassificationIdentifier)).ToList();
        }

        var key = $"{groupsKey}:{string.Join('\n', classifications)}";
        if (_read.TryGetValue(key, out var read))
            return read;

        return _read[key] = await ReadAsync(Rights.Where(r =>
            r.UseCaseId == useCaseId && groups.Contains(r.UserGroupId) && classifications.Contains(r.ClassificationIdentifier)), ct);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyDictionary<string, Accessibility>> GetAccessibilitiesAsync(
        Guid useCaseId, IEnumerable<string> userGroupIds, CancellationToken ct = default)
    {
        var groups = GroupsOf(userGroupIds);
        if (groups.Count == 0)
            return new Dictionary<string, Accessibility>();

        var key = $"{useCaseId}:{string.Join(',', groups)}";
        if (_accessibilities.TryGetValue(key, out var read))
            return read;

        return _accessibilities[key] = await AccessibilitiesAsync(
            Rights.Where(r => r.UseCaseId == useCaseId && groups.Contains(r.UserGroupId)), ct);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyDictionary<string, Accessibility>> GetUseCaseAccessibilitiesAsync(Guid useCaseId, CancellationToken ct = default)
    {
        var key = useCaseId.ToString();
        if (_accessibilities.TryGetValue(key, out var read))
            return read;

        return _accessibilities[key] = await AccessibilitiesAsync(Rights.Where(r => r.UseCaseId == useCaseId), ct);
    }

    /// <summary>The group IDs that are GUIDs, sorted; any other cannot have a right.</summary>
    private static List<Guid> GroupsOf(IEnumerable<string> userGroupIds) =>
        userGroupIds
            .Select(id => Guid.TryParse(id, out var group) ? group : (Guid?)null)
            .OfType<Guid>()
            .Distinct()
            .Order()
            .ToList();

    /// <summary>The known rights in <paramref name="rights"/>, one per group, classification and property.</summary>
    private async Task<IReadOnlyList<AccessRight>> ReadAsync(IQueryable<ProjectedClassificationRights> rights, CancellationToken ct)
    {
        var result = new List<AccessRight>();
        await foreach (var row in rights
            .Select(r => new { r.UseCaseId, r.UserGroupId, r.ClassificationIdentifier, r.Properties })
            .AsAsyncEnumerable()
            .WithCancellation(ct))
        {
            var classification = Shared(row.ClassificationIdentifier);
            foreach (var property in row.Properties)
            {
                var right = ToPropertyRight(property.Right);
                if (right == PropertyRight.None)
                    continue;

                result.Add(new AccessRight
                {
                    UseCaseId = row.UseCaseId,
                    UserGroupId = row.UserGroupId,
                    ClassificationIdentifier = classification,
                    PropertyIdentifier = Shared(property.PropertyIdentifier),
                    Right = right
                });
            }
        }

        return result;
    }

    /// <summary>
    /// The accessibility per classification over the rights of every group in <paramref name="rights"/>:
    /// full control when every right on it is Write, read and write when there are both, read only when
    /// there are Read rights only. The rows are streamed; only two flags per classification are kept.
    /// </summary>
    private static async Task<IReadOnlyDictionary<string, Accessibility>> AccessibilitiesAsync(
        IQueryable<ProjectedClassificationRights> rights, CancellationToken ct)
    {
        var found = new Dictionary<string, (bool Write, bool Read)>(StringComparer.Ordinal);
        await foreach (var row in rights
            .Select(r => new { r.ClassificationIdentifier, r.Properties })
            .AsAsyncEnumerable()
            .WithCancellation(ct))
        {
            found.TryGetValue(row.ClassificationIdentifier, out var seen);
            foreach (var property in row.Properties)
            {
                seen.Write |= property.Right == AccessRights.Write;
                seen.Read |= property.Right == AccessRights.Read;
            }

            found[row.ClassificationIdentifier] = seen;
        }

        var accessibilities = new Dictionary<string, Accessibility>(found.Count, StringComparer.Ordinal);
        foreach (var (classification, seen) in found)
        {
            // Only rights of a newer contract, which count as none.
            if (!seen.Read && !seen.Write)
                continue;

            accessibilities[classification] = !seen.Read ? Accessibility.FullControl
                : !seen.Write ? Accessibility.ReadOnly
                : Accessibility.ReadWrite;
        }

        return accessibilities;
    }

    /// <summary>The string kept for <paramref name="identifier"/>, so the rights share one per identifier.</summary>
    private string Shared(string identifier)
    {
        if (_identifiers.TryGetValue(identifier, out var shared))
            return shared;

        _identifiers[identifier] = identifier;
        return identifier;
    }

    // The projection keeps only known rights; anything else would be a newer contract and counts as none.
    private static PropertyRight ToPropertyRight(string right) => right switch
    {
        AccessRights.Write => PropertyRight.Write,
        AccessRights.Read => PropertyRight.Read,
        _ => PropertyRight.None
    };
}
