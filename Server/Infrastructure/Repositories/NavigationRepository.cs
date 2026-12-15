// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Navigation;
using Gaeco.Instance.Domain.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Gaeco.Instance.Infrastructure.Repositories;

/// <summary>
/// The elements and their values come from the metadata rows, the relations from what the use case
/// holds of them (<c>relation_membership</c>), both in PostgreSQL; the graph database is not asked.
/// </summary>
public class NavigationRepository(InstanceServiceDbContext dbContext) : INavigationRepository
{
    /// <inheritdoc />
    public async Task<InstancePage> QueryAsync(InstanceQuery query, CancellationToken ct = default)
    {
        if (query.ClassificationIds.Count == 0 || (query.NeighboursOf is not null && query.Relations.Count == 0))
            return new InstancePage();

        var page = new InstanceQuerySql(query);
        var pageSql = page.PageSql();
        var items = await dbContext.InstanceMetadata
            .FromSqlRaw(pageSql, [.. page.Parameters])
            .AsNoTracking()
            .ToListAsync(ct);

        var count = new InstanceQuerySql(query);
        var countSql = count.CountSql();
        var total = await dbContext.Database.SqlQueryRaw<int>(countSql, [.. count.Parameters]).SingleAsync(ct);

        var valueCounts = new Dictionary<string, List<ValueCount>>(StringComparer.Ordinal);
        foreach (var key in query.CountValuesOf.Distinct(StringComparer.Ordinal))
        {
            var sql = new InstanceQuerySql(query);
            var valueSql = sql.ValueCountSql(key);
            valueCounts[key] = await dbContext.Database
                .SqlQueryRaw<ValueCount>(valueSql, [.. sql.Parameters])
                .ToListAsync(ct);
        }

        return new InstancePage
        {
            Items = items,
            Via = query.NeighboursOf is { } element ? await ViaAsync(query, element, items.Select(i => i.Id).ToList(), ct) : new(StringComparer.Ordinal),
            Total = total,
            ValueCounts = valueCounts,
        };
    }

    /// <inheritdoc />
    /// <remarks>Grouped in PostgreSQL, so only the counts travel.</remarks>
    public async Task<IReadOnlyList<RelationCount>> CountRelationsAsync(Guid useCaseId, string instanceId, CancellationToken ct = default)
    {
        var relations = dbContext.RelationMemberships.AsNoTracking().Where(r => r.UseCaseId == useCaseId);
        var active = dbContext.InstanceMetadata.AsNoTracking().Where(m => m.Status != InstanceStatus.Archived);

        var outgoing = await (
                from relation in relations
                where relation.SubjectId == instanceId
                join other in active on relation.ObjectId equals other.Id
                group relation by new { relation.PredicateUri, other.ClassificationId } into g
                select new { g.Key.PredicateUri, g.Key.ClassificationId, Count = g.Count() })
            .ToListAsync(ct);

        var incoming = await (
                from relation in relations
                where relation.ObjectId == instanceId
                join other in active on relation.SubjectId equals other.Id
                group relation by new { relation.PredicateUri, other.ClassificationId } into g
                select new { g.Key.PredicateUri, g.Key.ClassificationId, Count = g.Count() })
            .ToListAsync(ct);

        return
        [
            .. outgoing.Select(c => new RelationCount { PredicateUri = c.PredicateUri, Direction = RelationDirection.Outgoing, ClassificationId = c.ClassificationId, Count = c.Count }),
            .. incoming.Select(c => new RelationCount { PredicateUri = c.PredicateUri, Direction = RelationDirection.Incoming, ClassificationId = c.ClassificationId, Count = c.Count }),
        ];
    }

    /// <summary>Per listed neighbour, the followed relations that connect it to the element.</summary>
    private async Task<Dictionary<string, List<FollowedRelation>>> ViaAsync(
        InstanceQuery query, string element, List<string> ids, CancellationToken ct)
    {
        var via = new Dictionary<string, List<FollowedRelation>>(StringComparer.Ordinal);
        if (ids.Count == 0)
            return via;

        var outgoing = query.Relations.Where(r => r.Direction == RelationDirection.Outgoing).Select(r => r.PredicateUri).Distinct().ToList();
        var incoming = query.Relations.Where(r => r.Direction == RelationDirection.Incoming).Select(r => r.PredicateUri).Distinct().ToList();

        var rows = await dbContext.RelationMemberships.AsNoTracking()
            .Where(r => r.UseCaseId == query.UseCaseId
                && ((r.SubjectId == element && ids.Contains(r.ObjectId) && outgoing.Contains(r.PredicateUri))
                    || (r.ObjectId == element && ids.Contains(r.SubjectId) && incoming.Contains(r.PredicateUri))))
            .Select(r => new { r.SubjectId, r.PredicateUri, r.ObjectId })
            .ToListAsync(ct);

        foreach (var row in rows)
        {
            var (id, relation) = row.SubjectId == element && outgoing.Contains(row.PredicateUri)
                ? (row.ObjectId, new FollowedRelation(row.PredicateUri, RelationDirection.Outgoing))
                : (row.SubjectId, new FollowedRelation(row.PredicateUri, RelationDirection.Incoming));
            if (!via.TryGetValue(id, out var list))
                via[id] = list = [];
            if (!list.Contains(relation))
                list.Add(relation);
        }

        return via;
    }
}
