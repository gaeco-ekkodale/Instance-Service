// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Api.Utilities.Provider;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Enums;
using NSubstitute;

namespace Gaeco.Instance.Api.Tests.TestData;

/// <summary>
/// Lets a substitute <see cref="IAccessRightsProvider"/> answer from a fixed set of rights, filtered
/// by use case and user group the way <see cref="AccessRightsProvider"/> filters the projection.
/// </summary>
public static class AccessRightsStubs
{
    /// <summary>Answers every read of <paramref name="provider"/> from <paramref name="rights"/>.</summary>
    /// <param name="provider">The substitute.</param>
    /// <param name="rights">The rights the projection holds.</param>
    public static void ReturnsRights(this IAccessRightsProvider provider, IEnumerable<AccessRight> rights)
    {
        var all = rights.ToList();

        IEnumerable<AccessRight> OfUseCase(Guid useCaseId) => all.Where(r => r.UseCaseId == useCaseId);

        provider.GetAccessRightsAsync(Arg.Any<Guid>(), Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var groups = call.ArgAt<IEnumerable<string>>(1)
                    .Select(id => Guid.TryParse(id, out var group) ? group : (Guid?)null)
                    .OfType<Guid>()
                    .ToHashSet();
                return (IReadOnlyList<AccessRight>)OfUseCase(call.ArgAt<Guid>(0)).Where(r => groups.Contains(r.UserGroupId)).ToList();
            });

        provider.GetAccessRightsAsync(
                Arg.Any<Guid>(), Arg.Any<IEnumerable<string>>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var groups = GroupsOf(call.ArgAt<IEnumerable<string>>(1));
                var classifications = call.ArgAt<IReadOnlyCollection<string>>(2).ToHashSet();
                return (IReadOnlyList<AccessRight>)OfUseCase(call.ArgAt<Guid>(0))
                    .Where(r => groups.Contains(r.UserGroupId) && classifications.Contains(r.ClassificationIdentifier))
                    .ToList();
            });

        provider.GetAccessibilitiesAsync(Arg.Any<Guid>(), Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var groups = GroupsOf(call.ArgAt<IEnumerable<string>>(1));
                return Accessibilities(OfUseCase(call.ArgAt<Guid>(0)).Where(r => groups.Contains(r.UserGroupId)));
            });

        provider.GetUseCaseAccessibilitiesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => Accessibilities(OfUseCase(call.ArgAt<Guid>(0))));
    }

    private static HashSet<Guid> GroupsOf(IEnumerable<string> groupIds) =>
        groupIds.Select(id => Guid.TryParse(id, out var group) ? group : (Guid?)null).OfType<Guid>().ToHashSet();

    /// <summary>The accessibility per classification, as <see cref="AccessRightsProvider"/> counts it in the database.</summary>
    private static IReadOnlyDictionary<string, Accessibility> Accessibilities(IEnumerable<AccessRight> rights) =>
        rights
            .Where(r => r.Right is PropertyRight.Read or PropertyRight.Write)
            .GroupBy(r => r.ClassificationIdentifier)
            .ToDictionary(
                group => group.Key,
                group => group.All(r => r.Right == PropertyRight.Write) ? Accessibility.FullControl
                    : group.Any(r => r.Right == PropertyRight.Write) ? Accessibility.ReadWrite
                    : Accessibility.ReadOnly);
}
