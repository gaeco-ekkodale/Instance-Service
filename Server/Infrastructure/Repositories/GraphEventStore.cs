// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Domain.Repositories;
using Gaeco.Instance.Domain.Models.Graph;
using Microsoft.EntityFrameworkCore;

namespace Gaeco.Instance.Infrastructure.Repositories;

/// <summary>
/// <see cref="IGraphEventStore"/> over PostgreSQL. The table is small: it is empty whenever imports
/// arrive in a sensible order.
/// </summary>
public class GraphEventStore(InstanceServiceDbContext dbContext) : IGraphEventStore
{
    /// <summary>How many IDs one statement of a batched lookup or release carries.</summary>
    private const int IdChunkSize = 500;

    /// <inheritdoc />
    public Task<bool> AnyParked(CancellationToken cancellationToken = default) =>
        dbContext.PendingRelations.AnyAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<PendingRelation>> WaitingFor(
        IReadOnlyCollection<string> nodeIds, CancellationToken cancellationToken = default)
    {
        var found = new Dictionary<Guid, PendingRelation>();
        foreach (var chunk in nodeIds.Distinct().Chunk(IdChunkSize))
        {
            // One lookup per column, each by its index, a row at both ends coming twice: with an OR
            // across both columns PostgreSQL scans the whole table.
            var rows = await dbContext.PendingRelations
                .AsNoTracking()
                .Where(r => EF.Parameter(chunk).Contains(r.SubjectId))
                .Concat(dbContext.PendingRelations
                    .AsNoTracking()
                    .Where(r => EF.Parameter(chunk).Contains(r.ObjectId)))
                .ToListAsync(cancellationToken);
            foreach (var row in rows)
                found[row.Id] = row;
        }

        return found.Values.OrderBy(r => r.ReceivedAt).ToList();
    }

    /// <inheritdoc />
    public async Task Park(IReadOnlyCollection<PendingRelation> relations, CancellationToken cancellationToken = default)
    {
        // Narrowed by subject in SQL and matched exactly here: EF translates no IN over tuples.
        var wanted = new Dictionary<(string, string, string), PendingRelation>();
        foreach (var relation in relations)
            wanted.TryAdd((relation.SubjectId, relation.PropertyUri, relation.ObjectId), relation);

        foreach (var chunk in wanted.Keys.Select(key => key.Item1).Distinct().Chunk(IdChunkSize))
        {
            var parked = await dbContext.PendingRelations
                .AsNoTracking()
                .Where(r => EF.Parameter(chunk).Contains(r.SubjectId))
                .Select(r => new { r.SubjectId, r.PropertyUri, r.ObjectId })
                .ToListAsync(cancellationToken);
            foreach (var row in parked)
                wanted.Remove((row.SubjectId, row.PropertyUri, row.ObjectId));
        }

        if (wanted.Count == 0)
            return;

        dbContext.PendingRelations.AddRange(wanted.Values);
        await dbContext.SaveChangesAsync(cancellationToken);
        foreach (var relation in wanted.Values)
            dbContext.Entry(relation).State = EntityState.Detached;
    }

    /// <inheritdoc />
    public async Task ReleaseTouching(IEnumerable<string> nodeIds, CancellationToken cancellationToken = default)
    {
        // One deletion per column, so that each can use its index, as in WaitingFor.
        foreach (var chunk in nodeIds.Distinct().Chunk(IdChunkSize))
        {
            await dbContext.PendingRelations
                .Where(r => EF.Parameter(chunk).Contains(r.SubjectId))
                .ExecuteDeleteAsync(cancellationToken);
            await dbContext.PendingRelations
                .Where(r => EF.Parameter(chunk).Contains(r.ObjectId))
                .ExecuteDeleteAsync(cancellationToken);
        }
    }

    /// <inheritdoc />
    public async Task Release(
        IReadOnlyCollection<(string SubjectId, string PropertyUri, string ObjectId)> relations,
        CancellationToken cancellationToken = default)
    {
        // Narrowed by subject in SQL and matched exactly here: EF translates no IN over tuples.
        var wanted = relations.ToHashSet();
        foreach (var chunk in wanted.Select(r => r.SubjectId).Distinct().Chunk(IdChunkSize))
        {
            var candidates = await dbContext.PendingRelations
                .AsNoTracking()
                .Where(r => EF.Parameter(chunk).Contains(r.SubjectId))
                .Select(r => new { r.Id, r.SubjectId, r.PropertyUri, r.ObjectId })
                .ToListAsync(cancellationToken);

            var ids = candidates
                .Where(r => wanted.Contains((r.SubjectId, r.PropertyUri, r.ObjectId)))
                .Select(r => r.Id)
                .ToList();

            if (ids.Count > 0)
            {
                await dbContext.PendingRelations
                    .Where(r => EF.Parameter(ids).Contains(r.Id))
                    .ExecuteDeleteAsync(cancellationToken);
            }
        }
    }
}
