// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Collections;
using System.Text.Json;
using Gremlin.Net.Process.Traversal;
using Gremlin.Net.Structure;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Graph;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Gaeco.Instance.Infrastructure.Repositories;

using Instance = Gaeco.Instance.Domain.Models.Instance;

/// <summary>The relations a filtered graph is read from.</summary>
public partial class GremlinInstanceRepository
{
    /// <summary>
    /// Up to how many instances meeting a condition are looked up one by one; beyond, their
    /// classifications are read in pages and the others dropped, which is faster for many.
    /// </summary>
    private const int AnchorLookups = 2_000;

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> GetPredicates(CancellationToken ct = default)
    {
        // Every predicate is an edge type of its own (ArcadeDbGraphWriter.EnsureEdgeTypes, AddE).
        var types = await arcade.Sql("SELECT name FROM schema:types WHERE type = 'edge'", ct: ct);
        return types.ValueKind != JsonValueKind.Array
            ? []
            : types.EnumerateArray()
                .Select(type => type.TryGetProperty("name", out var name) ? name.GetString() : null)
                .OfType<string>()
                .ToList();
    }

    /// <inheritdoc />
    /// <remarks>
    /// With a condition on subject or object, the instances meeting it are found in PostgreSQL and
    /// their relations read from them, from the side with fewer; with predicates only, the edges
    /// of each predicate are read by their type.
    /// </remarks>
    public Task<GraphPart> GetRelationCandidates(
        Guid useCaseId, IReadOnlyCollection<string> classificationIds, RelationCandidateQuery query, CancellationToken ct = default) =>
        ConcurrentDeletes.Read(() => GetRelationCandidatesOnce(useCaseId, classificationIds, query, ct), ct);

    private async Task<GraphPart> GetRelationCandidatesOnce(
        Guid useCaseId, IReadOnlyCollection<string> classificationIds, RelationCandidateQuery query, CancellationToken ct)
    {
        var classifications = classificationIds.ToHashSet(StringComparer.Ordinal);
        var predicates = query.Predicates?.ToHashSet(StringComparer.Ordinal);
        if (classifications.Count == 0 || predicates is { Count: 0 })
            return GraphPart.Empty;

        var subjects = query.Subject is null ? null : await Meeting(useCaseId, classifications, query.Subject, query.ReadableClassifications, ct);
        var objects = query.Object is null ? null : await Meeting(useCaseId, classifications, query.Object, query.ReadableClassifications, ct);
        if (subjects is { Count: 0 } || objects is { Count: 0 })
            return GraphPart.Empty;

        var labels = predicates?.ToArray() ?? [];
        List<CandidateEdge> edges;
        if (subjects is null && objects is null)
            edges = await EdgesOfPredicates(labels, ct);
        else if (objects is null || (subjects is not null && subjects.Count <= objects.Count))
            edges = await EdgesAt(subjects!, outgoing: true, labels, ct);
        else
            edges = await EdgesAt(objects, outgoing: false, labels, ct);

        // As the whole graph shows them: both ends active and held, at least one an instance read.
        var held = await ActiveHeldBy(useCaseId, edges.SelectMany(edge => new[] { edge.Subject.Id, edge.Object.Id }).ToHashSet(StringComparer.Ordinal), ct);
        bool Read(CandidateEnd end) =>
            held.Contains(end.Id) && classifications.Contains(end.ClassificationId) && end.Status != InstanceStatus.Archived;

        var instances = new Dictionary<string, Instance>(StringComparer.Ordinal);
        var relations = new List<InstanceRelation>();
        var seen = new HashSet<(string, string, string)>();
        foreach (var edge in edges)
        {
            if (!held.Contains(edge.Subject.Id) || !held.Contains(edge.Object.Id))
                continue;

            var subjectRead = Read(edge.Subject);
            var objectRead = Read(edge.Object);
            if (!subjectRead && !objectRead)
                continue;
            if (predicates is not null && !predicates.Contains(edge.PredicateUri))
                continue;
            if (subjects is not null && !(subjectRead && subjects.ContainsKey(edge.Subject.Id)))
                continue;
            if (objects is not null && !(objectRead && objects.ContainsKey(edge.Object.Id)))
                continue;
            if (!seen.Add((edge.Subject.Id, edge.PredicateUri, edge.Object.Id)))
                continue;

            relations.Add(new InstanceRelation { SubjectId = edge.Subject.Id, PredicateUri = edge.PredicateUri, ObjectId = edge.Object.Id });
            if (subjectRead)
                instances.TryAdd(edge.Subject.Id, edge.Subject.ToInstance());
            if (objectRead)
                instances.TryAdd(edge.Object.Id, edge.Object.ToInstance());
        }

        return new GraphPart(instances.Values.ToList(), relations);
    }

    /// <summary>
    /// The IDs of the active instances of the classifications that the use case holds and that meet
    /// the condition, by classification.
    /// </summary>
    private async Task<Dictionary<string, string>> Meeting(
        Guid useCaseId, IReadOnlySet<string> classifications, InstanceCondition condition, IReadOnlySet<string> readable, CancellationToken ct)
    {
        var meeting = new Dictionary<string, string>(StringComparer.Ordinal);
        if (dbContext.Database.IsNpgsql())
        {
            var sql = new InstanceConditionSql(readable);
            var where = sql.Of(condition);
            var rows = dbContext.Database.SqlQueryRaw<MeetingRow>(
                $"SELECT m.\"Id\", m.\"ClassificationId\" FROM {InstanceQuerySql.Table} AS m " +
                $"WHERE m.\"ClassificationId\" = ANY({sql.Add(NpgsqlDbType.Array | NpgsqlDbType.Text, classifications.ToArray())}) " +
                $"AND m.\"Status\" <> {sql.Add(NpgsqlDbType.Text, InstanceStatus.Archived)} " +
                $"AND EXISTS (SELECT 1 FROM instance_membership AS im WHERE im.instance_id = m.\"Id\" AND im.use_case_id = {sql.Add(NpgsqlDbType.Uuid, useCaseId)}) " +
                $"AND {where}",
                [.. sql.Parameters]);

            await foreach (var row in rows.AsAsyncEnumerable().WithCancellation(ct))
                meeting[row.Id] = row.ClassificationId;
            return meeting;
        }

        // Other providers (the tests): the condition is evaluated here, one row at a time.
        var candidates = HeldIn(useCaseId).Where(instance => classifications.Contains(instance.ClassificationId) && instance.Status != InstanceStatus.Archived);
        await foreach (var instance in candidates.AsAsyncEnumerable().WithCancellation(ct))
        {
            if (condition.Holds(instance, readable))
                meeting[instance.Id] = instance.ClassificationId;
        }

        return meeting;
    }

    /// <summary>
    /// The edges at the given instances, outgoing or incoming, of the given predicates or, without
    /// any, of all, each with both its ends.
    /// </summary>
    private async Task<List<CandidateEdge>> EdgesAt(
        IReadOnlyDictionary<string, string> at, bool outgoing, string[] labels, CancellationToken ct)
    {
        // Looked up one by one; many are read with their classifications and the others dropped.
        IEnumerable<Func<GraphTraversal<object, Vertex>>> traversals = at.Count <= AnchorLookups
            ? at.Keys.Chunk(UnionChunkSize).Select(chunk => (Func<GraphTraversal<object, Vertex>>)(() => Bulk.Inject<object>(0)
                .Union<Vertex>(chunk.Select(id => (ITraversal)__.V().Has("Instance", "Id", id)).ToArray())
                .Not(Archived())))
            : (await PagesOf(at.Values.Distinct(StringComparer.Ordinal).ToArray(), ct)).Select(page => page.Traversal);

        var edges = new List<CandidateEdge>();
        await InTurns(traversals, async traversal =>
        {
            var rows = await traversal()
                .Project<object>("Id", "Name", "ClassificationId", "Version", "Status", "Edges")
                .By(StringOf("Id"))
                .By(StringOf("Name"))
                .By(StringOf("ClassificationId"))
                .By(VersionOf())
                .By(StringOf("Status"))
                .By((outgoing ? __.OutE(labels) : __.InE(labels))
                    .Project<object>("PredicateUri", "End")
                    .By(T.Label)
                    .By(EndOf(outgoing ? __.InV() : __.OutV()))
                    .Select<object>(Column.Values)
                    .Fold())
                .Select<object>(Column.Values)
                .Promise(t => t.ToList(), ct);

            lock (edges)
            {
                foreach (var row in rows.OfType<IList>())
                {
                    var vertex = CandidateEnd.Of(row);
                    if (!at.ContainsKey(vertex.Id))
                        continue;

                    foreach (var edge in ((IList)row[5]!).OfType<IList>())
                    {
                        var end = CandidateEnd.Of((IList)edge[1]!);
                        var predicate = edge[0]?.ToString() ?? string.Empty;
                        edges.Add(outgoing ? new CandidateEdge(vertex, predicate, end) : new CandidateEdge(end, predicate, vertex));
                    }
                }
            }

            return 0;
        }, ct);

        return edges;
    }

    /// <summary>The edges of each predicate, each with both its ends.</summary>
    private async Task<List<CandidateEdge>> EdgesOfPredicates(string[] predicates, CancellationToken ct)
    {
        var edges = new List<CandidateEdge>();
        await InTurns(predicates, async predicate =>
        {
            var rows = await Bulk.E().HasLabel(predicate)
                .Project<object>("Subject", "Object")
                .By(EndOf(__.OutV()))
                .By(EndOf(__.InV()))
                .Select<object>(Column.Values)
                .Promise(t => t.ToList(), ct);

            lock (edges)
            {
                foreach (var row in rows.OfType<IList>())
                    edges.Add(new CandidateEdge(CandidateEnd.Of((IList)row[0]!), predicate, CandidateEnd.Of((IList)row[1]!)));
            }

            return 0;
        }, ct);

        return edges;
    }

    /// <summary>An end of an edge with the columns of <see cref="CandidateEnd.Of"/>.</summary>
    private static GraphTraversal<object, ICollection<object>> EndOf(GraphTraversal<object, Vertex> end) =>
        end.Project<object>("Id", "Name", "ClassificationId", "Version", "Status")
            .By(StringOf("Id"))
            .By(StringOf("Name"))
            .By(StringOf("ClassificationId"))
            .By(VersionOf())
            .By(StringOf("Status"))
            .Select<object>(Column.Values);

    /// <summary>An edge as read, with both its ends.</summary>
    private sealed record CandidateEdge(CandidateEnd Subject, string PredicateUri, CandidateEnd Object);

    /// <summary>An end of an edge as read: ID, name, classification, version and status of the vertex.</summary>
    private sealed record CandidateEnd(string Id, string Name, string ClassificationId, long Version, string Status)
    {
        /// <summary>The end of a row whose first columns are ID, name, classification, version and status.</summary>
        public static CandidateEnd Of(IList row)
        {
            var status = row[4]?.ToString() ?? string.Empty;
            return new CandidateEnd(
                row[0]?.ToString() ?? string.Empty,
                row[1]?.ToString() ?? string.Empty,
                row[2]?.ToString() ?? string.Empty,
                Convert.ToInt64(row[3] ?? 0L),
                status.Length == 0 ? InstanceStatus.Active : status);
        }

        /// <summary>The instance of the end, as the whole graph reads it.</summary>
        public Instance ToInstance() => new() { Id = Id, Name = Name, ClassificationId = ClassificationId, Version = Version, Status = Status };
    }
}

/// <summary>An instance meeting a condition, as SQL returns it.</summary>
internal sealed class MeetingRow
{
    /// <summary>The ID.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>The classification.</summary>
    public string ClassificationId { get; set; } = string.Empty;
}

/// <summary>
/// Turns an <see cref="InstanceCondition"/> into SQL over the metadata rows (alias <c>m</c>). Every
/// comparison is false, not <c>NULL</c>, where a value is missing, so <c>NOT</c> negates exactly; a
/// value is read only where the classification is readable. All input travels as parameters.
/// </summary>
internal sealed class InstanceConditionSql(IReadOnlySet<string> readable)
{
    private readonly List<NpgsqlParameter> _parameters = [];
    private string? _readable;

    /// <summary>The parameters the SQL refers to.</summary>
    public IReadOnlyList<NpgsqlParameter> Parameters => _parameters;

    /// <summary>The SQL of a condition.</summary>
    public string Of(InstanceCondition condition) => condition switch
    {
        FieldCondition field => Field(field),
        AllOf all => all.Conditions.Count == 0 ? "TRUE" : $"({string.Join(" AND ", all.Conditions.Select(Of))})",
        AnyOf any => any.Conditions.Count == 0 ? "FALSE" : $"({string.Join(" OR ", any.Conditions.Select(Of))})",
        NoneOf none => $"(NOT {Of(none.Condition)})",
        _ => throw new NotSupportedException($"No SQL for {condition.GetType().Name}."),
    };

    /// <summary>Adds a parameter and returns its name.</summary>
    public string Add(NpgsqlDbType type, object value)
    {
        var name = $"@c{_parameters.Count}";
        _parameters.Add(new NpgsqlParameter(name, type) { Value = value });
        return name;
    }

    private string Field(FieldCondition field)
    {
        var text = field.Field switch
        {
            InstanceField.Id => "m.\"Id\"",
            InstanceField.Name => "m.\"Name\"",
            InstanceField.ClassificationId => "m.\"ClassificationId\"",
            _ => $"(CASE WHEN m.\"ClassificationId\" = ANY({Readable()}) THEN m.\"Properties\" ->> {Add(NpgsqlDbType.Text, field.Key ?? string.Empty)} END)",
        };

        var value = Add(NpgsqlDbType.Text, field.Value);
        // = compares byte by byte under a deterministic collation, strpos finds the bytes: both as C# ordinally.
        var test = field.Comparison == TextComparison.Is ? $"{text} = {value}" : $"strpos({text}, {value}) > 0";
        return $"COALESCE({test}, FALSE)";
    }

    private string Readable() => _readable ??= Add(NpgsqlDbType.Array | NpgsqlDbType.Text, readable.ToArray());
}
