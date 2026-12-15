// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Projection;
using Gaeco.Guideline.Projection;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Gaeco.Instance.Infrastructure.Repositories;

/// <summary>
/// <see cref="IDeactivatedClassificationStore"/> over the table <c>deactivated_classification</c>,
/// compared with the guideline projection (<see cref="IGuidelineQueries"/>) in SQL. Every write happens
/// at once, so a later read in the same transaction sees it.
/// </summary>
public class DeactivatedClassificationStore(
    InstanceServiceDbContext dbContext, IGuidelineQueries guidelines, IAccessQueries access) : IDeactivatedClassificationStore
{
    /// <summary>How many identifiers one statement carries.</summary>
    private const int IdChunkSize = 500;

    /// <inheritdoc />
    /// <remarks>
    /// One query: the classification identifiers of the instance metadata (in the collation "C" of the
    /// projections) and of the access rights, without those a guideline defines or already marked.
    /// </remarks>
    public async Task<IReadOnlyList<string>> DeactivateUndefined(CancellationToken ct = default)
    {
        var named = dbContext.InstanceMetadata.Select(instance => EF.Functions.Collate(instance.ClassificationId, "C"))
            .Union(access.ClassificationRights.Select(rights => rights.ClassificationIdentifier));
        var undefined = await named
            .Where(identifier => !guidelines.Classifications.Any(classification => classification.Identifier == identifier)
                && !dbContext.DeactivatedClassifications.Any(marked => marked.Identifier == identifier))
            .OrderBy(identifier => identifier)
            .ToListAsync(ct);
        if (undefined.Count == 0)
            return [];

        var since = DateTimeOffset.UtcNow;
        dbContext.DeactivatedClassifications.AddRange(
            undefined.Select(identifier => new DeactivatedClassification { Identifier = identifier, Since = since }));
        await dbContext.SaveChangesAsync(ct);
        return undefined;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> ReactivateDefined(CancellationToken ct = default)
    {
        var defined = dbContext.DeactivatedClassifications
            .Where(marked => guidelines.Classifications.Any(classification => classification.Identifier == marked.Identifier));
        var identifiers = await defined.Select(marked => marked.Identifier).OrderBy(identifier => identifier).ToListAsync(ct);
        if (identifiers.Count > 0)
            await defined.ExecuteDeleteAsync(ct);
        return identifiers;
    }

    /// <inheritdoc />
    public async Task<IReadOnlySet<string>> Deactivated(IReadOnlyCollection<string> identifiers, CancellationToken ct = default)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var chunk in identifiers.Distinct().Chunk(IdChunkSize))
        {
            found.UnionWith(await dbContext.DeactivatedClassifications
                .AsNoTracking()
                .Where(classification => chunk.Contains(classification.Identifier))
                .Select(classification => classification.Identifier)
                .ToListAsync(ct));
        }

        return found;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DeactivatedClassification>> List(CancellationToken ct = default) =>
        await dbContext.DeactivatedClassifications
            .AsNoTracking()
            .OrderBy(classification => classification.Identifier)
            .ToListAsync(ct);
}
