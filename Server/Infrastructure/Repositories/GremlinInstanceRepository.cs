// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Infrastructure.Exceptions;
using Gaeco.Instance.Domain.Repositories;
using Gaeco.Instance.Domain.Models;
using Gremlin.Net.Driver;
using Gremlin.Net.Process.Traversal;
using Gremlin.Net.Structure;
using Microsoft.EntityFrameworkCore;
using System.Collections;
using Gaeco.Instance.Domain.Models.Graph;
using Newtonsoft.Json;
using Npgsql;
using NpgsqlTypes;

namespace Gaeco.Instance.Infrastructure.Repositories;

using Instance = Gaeco.Instance.Domain.Models.Instance;

/// <summary>
/// Implementation of <see cref="IInstanceRepository"/> that uses ArcadeDB via native Gremlin (port 8182).
/// All graph operations are performed through the Gremlin.Net bytecode API (op=bytecode) using a
/// <see cref="GraphTraversalSource"/>; metadata is persisted to PostgreSQL.
///
/// Comparison with InstanceRepository.cs (Neo4j version):
/// - Instead of graphClient.Cypher.Match(...) → g.V().Has(...)
/// - Instead of graphClient.Tx.BeginTransaction() → no explicit transaction management required
/// - Instead of MATCH (n:Instance) WHERE n.Id = $id → g.V().Has("Instance", "Id", id)
/// - The PostgreSQL part (dbContext) is identical
/// </summary>
public partial class GremlinInstanceRepository(GraphTraversalSource g, InstanceServiceDbContext dbContext, ArcadeDbHttp arcade) : IInstanceRepository
{
    /// <summary>How many IDs one lookup carries, in Gremlin (<c>within</c>) and in SQL (<c>IN</c>).</summary>
    private const int IdChunkSize = 500;

    /// <summary>How many vertices one traversal deletes.</summary>
    private const int WriteChunkSize = 200;

    /// <summary>How many IDs one metadata lookup carries, as one array parameter.</summary>
    private const int MetadataChunkSize = 5000;

    /// <summary>Upserts metadata rows given as parallel arrays.</summary>
    private const string UpsertMetadata = """

        INSERT INTO "InstanceMetadata" ("Id", "Name", "ClassificationId", "Properties", "Sources", "Version", "Status", "ArchivedBy", "ArchivedAt", "ArchiveCause")
        SELECT id, name, class, properties::jsonb, sources::jsonb, version, status, archived_by, archived_at, cause
        FROM unnest(@ids, @names, @classes, @properties, @sources, @versions, @statuses, @archivedBy, @archivedAt, @causes)
            AS t(id, name, class, properties, sources, version, status, archived_by, archived_at, cause)
        ON CONFLICT ("Id") DO UPDATE SET
            "Name" = EXCLUDED."Name", "ClassificationId" = EXCLUDED."ClassificationId",
            "Properties" = EXCLUDED."Properties", "Sources" = EXCLUDED."Sources", "Version" = EXCLUDED."Version", "Status" = EXCLUDED."Status",
            "ArchivedBy" = EXCLUDED."ArchivedBy", "ArchivedAt" = EXCLUDED."ArchivedAt", "ArchiveCause" = EXCLUDED."ArchiveCause"
        """;

    /// <summary>Adds memberships of nodes given as parallel arrays, or moves them to the generation given.</summary>
    private const string UpsertMemberships = """
        INSERT INTO instance_membership AS m (instance_id, use_case_id, generation)
        SELECT i, u, g FROM unnest(@ids, @useCases, @generations) AS t(i, u, g)
        ON CONFLICT (instance_id, use_case_id) DO UPDATE SET generation = EXCLUDED.generation
        WHERE m.generation <> EXCLUDED.generation
        """;

    /// <summary>
    /// Removes memberships of nodes in one use case. Not a join, so PostgreSQL never hashes the whole
    /// table for it, which spills to disk.
    /// </summary>
    private const string DeleteMemberships = """
        DELETE FROM instance_membership
        WHERE use_case_id = @useCase AND instance_id = ANY(@ids)
        """;

    /// <summary>Adds memberships of relations given as parallel arrays, or moves them to the generation given.</summary>
    private const string UpsertRelationMemberships = """
        INSERT INTO relation_membership AS r (subject_id, predicate_uri, object_id, use_case_id, generation)
        SELECT s, p, o, u, g FROM unnest(@subjects, @predicates, @objects, @useCases, @generations) AS t(s, p, o, u, g)
        ON CONFLICT (subject_id, predicate_uri, object_id, use_case_id) DO UPDATE SET generation = EXCLUDED.generation
        WHERE r.generation <> EXCLUDED.generation
        """;

    /// <summary>Reads the memberships of relations given as parallel arrays, each by the primary key.</summary>
    private const string SelectRelationMemberships = """
        SELECT r.subject_id, r.predicate_uri, r.object_id, r.use_case_id, r.generation
        FROM unnest(@subjects, @predicates, @objects) AS t(s, p, o)
        JOIN relation_membership r ON r.subject_id = t.s AND r.predicate_uri = t.p AND r.object_id = t.o
        """;

    /// <summary>
    /// Removes memberships of relations in one use case, given as parallel arrays. Each column is also
    /// matched with <c>ANY</c>, so PostgreSQL pairs only the rows the indexes find and never hashes the
    /// whole table, which spills to disk.
    /// </summary>
    private const string DeleteRelationMemberships = """
        DELETE FROM relation_membership r
        USING unnest(@subjects, @predicates, @objects) AS t(s, p, o)
        WHERE r.use_case_id = @useCase
          AND r.subject_id = ANY(@subjects) AND r.predicate_uri = ANY(@predicates) AND r.object_id = ANY(@objects)
          AND r.subject_id = t.s AND r.predicate_uri = t.p AND r.object_id = t.o
        """;

    /// <summary>
    /// How many results ArcadeDB sends per response message on the large reads. The server default
    /// of 64 makes a read of 170,000 edges take twice as long.
    /// </summary>
    private const int ReadBatchSize = 10_000;

    /// <summary>
    /// How many indexed lookups one traversal unions. ArcadeDB takes superlinearly longer the more
    /// branches a union has, empty ones too: 200 take 0.1 s, 400 take 0.9 s, 800 take 6 s.
    /// </summary>
    private const int UnionChunkSize = 50;

    /// <summary>
    /// How many traversals of one read run at once. More are not faster, and with ArcadeDB's 1 GB
    /// heap 30 at once made it close connections.
    /// </summary>
    private const int ParallelReads = 4;

    // Staged by the graph events of a batch, written by FlushStaged: the last state per vertex, and
    // each edge once in the order staged.
    private readonly Dictionary<string, StagedVertex> _stagedVertices = new(StringComparer.Ordinal);
    private readonly List<(string SubjectId, string ObjectId, string PredicateUri)> _stagedEdges = [];
    private readonly HashSet<(string, string, string)> _stagedEdgeKeys = [];

    // The metadata rows staged, by ID, and the IDs of those that were not stored before.
    private readonly Dictionary<string, InstanceMetaData> _stagedRows = new(StringComparer.Ordinal);
    private readonly HashSet<string> _stagedNew = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public FlushTimings FlushTimings { get; } = new();

    // Writes the staged graph in bulk; keeps the RIDs it has looked up for the flush.
    private readonly ArcadeDbGraphWriter _writer = new(arcade);

    // Staged deletions, each once: the instances, and the edges.
    private readonly HashSet<string> _stagedVertexDeletes = new(StringComparer.Ordinal);
    private readonly HashSet<(string SubjectId, string ObjectId, string PredicateUri)> _stagedEdgeDeletes = [];

    // Staged memberships, the last one per use case and node or relation winning: a hold in a
    // generation, or letting go. The nodes with a hold staged, which must not be deleted in the same flush.
    private readonly Dictionary<(Guid UseCaseId, string Id), (bool Holds, long Generation)> _stagedMemberships = [];
    private readonly Dictionary<(Guid UseCaseId, string SubjectId, string PredicateUri, string ObjectId), (bool Holds, long Generation)> _stagedRelationMemberships = [];
    private readonly HashSet<string> _stagedHolds = new(StringComparer.Ordinal);

    /// <summary>The traversal source for reads that return many results.</summary>
    private GraphTraversalSource Bulk => g.With(Tokens.ArgsBatchSize, ReadBatchSize);

    /// <inheritdoc />
    public Task<IEnumerable<Instance>> GetInstances(bool withMetadata = false, CancellationToken ct = default) =>
        ReadInstances<Vertex>(() => [Bulk.V().HasLabel("Instance").Not(Archived())], null, null, withMetadata, ct);

    /// <inheritdoc />
    public Task<IEnumerable<Instance>> GetInstances(
        Guid useCaseId, IReadOnlyCollection<string> classificationIds, bool withMetadata = false, CancellationToken ct = default)
    {
        var classifications = classificationIds.Distinct().ToArray();
        if (classifications.Length == 0)
            return Task.FromResult<IEnumerable<Instance>>([]);

        return ReadInstances(() => OfClassifications(classifications, Bulk), classifications, useCaseId, withMetadata, ct);
    }

    /// <inheritdoc />
    public Task<GraphPart> GetGraph(Guid useCaseId, IReadOnlyCollection<string> classificationIds, CancellationToken ct = default) =>
        ConcurrentDeletes.Read(() => GetGraphOnce(useCaseId, classificationIds, ct), ct);

    private async Task<GraphPart> GetGraphOnce(Guid useCaseId, IReadOnlyCollection<string> classificationIds, CancellationToken ct)
    {
        var classifications = classificationIds.Distinct().ToArray();
        if (classifications.Length == 0)
            return GraphPart.Empty;

        // The active instances the use case holds: the vertices and edge ends read are kept only if
        // they are among them, and their strings are the ones the result holds.
        var members = await ActiveMembers(useCaseId, ct);
        if (members.Count == 0)
            return GraphPart.Empty;

        var pages = await PagesOf(classifications, ct);
        var strings = new StringPool(members);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var instances = new List<Instance>();
        var relations = new List<InstanceRelation>();

        // One row per vertex with its outgoing edges: Gremlin.Net spends more time on a map per edge
        // than ArcadeDB on finding the edge, and the subject is read once instead of once per edge.
        // Each page becomes instances and relations as soon as it arrives, so only the rows of the
        // pages in flight are held.
        await InTurns(pages, async page =>
        {
            var rows = await page.Traversal()
                .Project<object>("Id", "Name", "ClassificationId", "Version", "Out")
                .By(StringOf("Id"))
                .By(StringOf("Name"))
                .By(StringOf("ClassificationId"))
                .By(VersionOf())
                .By(OutgoingEdges())
                .Select<object>(Column.Values)
                .Promise(t => t.ToList(), ct);

            lock (instances)
            {
                foreach (var row in rows.OfType<IList>())
                {
                    // A vertex of the classifications that another use case holds.
                    if (!members.Contains(row[0]?.ToString() ?? string.Empty))
                        continue;

                    // A vertex written meanwhile can move a page boundary and a vertex be read twice.
                    var instance = InstanceOf(row, strings);
                    if (!seen.Add(instance.Id))
                        continue;

                    instances.Add(instance);
                    foreach (var edge in ((IList)row[4]!).OfType<IList>())
                    {
                        if (members.Contains(edge[1]?.ToString() ?? string.Empty))
                            relations.Add(RelationOf(instance.Id, edge[0], edge[1], strings));
                    }
                }
            }

            return 0;
        }, ct);

        if (members.Count > instances.Count)
            relations.AddRange(await RelationsFromOutside(pages, seen, members, strings, ct));

        return new GraphPart(instances, relations);
    }

    /// <summary>
    /// The relations into the selected instances from the other instances the use case holds. Every
    /// incoming edge is read and those from inside are dropped here: <c>within</c> on hundreds of
    /// classifications makes ArcadeDB compare each of them per edge, or scan every instance.
    /// </summary>
    private async Task<List<InstanceRelation>> RelationsFromOutside(
        IReadOnlyList<Page> pages, IReadOnlySet<string> inside, IReadOnlySet<string> members, StringPool strings, CancellationToken ct)
    {
        var relations = new List<InstanceRelation>();
        await InTurns(pages, async page =>
        {
            var rows = await page.Traversal()
                .Project<object>("Id", "In")
                .By(StringOf("Id"))
                .By(__.InE().Project<object>("PredicateUri", "SubjectId")
                    .By(T.Label)
                    .By(__.OutV().Values<object>("Id"))
                    .Select<object>(Column.Values)
                    .Fold())
                .Select<object>(Column.Values)
                .Promise(t => t.ToList(), ct);

            lock (relations)
            {
                foreach (var row in rows.OfType<IList>())
                {
                    var objectId = strings.Of(row[0]);
                    if (!inside.Contains(objectId))
                        continue;

                    foreach (var edge in ((IList)row[1]!).OfType<IList>())
                    {
                        var subjectId = edge[1]?.ToString() ?? string.Empty;
                        if (!inside.Contains(subjectId) && members.Contains(subjectId))
                            relations.Add(RelationOf(strings.Of(subjectId), edge[0], objectId, strings));
                    }
                }
            }

            return 0;
        }, ct);

        return relations;
    }

    /// <summary>
    /// The most vertices one page of a read of whole classifications holds. A page arrives as one
    /// result, and Gremlin.Net holds its rows as objects, about 1.5 KB per vertex with three edges;
    /// with <see cref="ParallelReads"/> pages in flight that is about 30 MB, whatever the size of the graph.
    /// </summary>
    private const int PageSize = 5_000;

    /// <summary>
    /// A part of a read of whole classifications: up to <see cref="UnionChunkSize"/> small
    /// classifications together, or a range of the vertices of one large classification.
    /// </summary>
    /// <param name="Traversal">Starts a traversal over the active vertices of the page.</param>
    private sealed record Page(Func<GraphTraversal<object, Vertex>> Traversal);

    /// <summary>
    /// The pages that read the active vertices of the classifications, sized by the metadata rows per
    /// classification. A large classification is read in ranges over all its vertices, archived ones
    /// included, so that archiving one meanwhile moves no boundary; the last range is open, so that
    /// vertices added since the count are read too.
    /// </summary>
    private async Task<IReadOnlyList<Page>> PagesOf(string[] classifications, CancellationToken ct)
    {
        var counts = await dbContext.InstanceMetadata
            .AsNoTracking()
            .Where(instance => classifications.Contains(instance.ClassificationId))
            .GroupBy(instance => instance.ClassificationId)
            .Select(group => new { group.Key, Count = group.Count() })
            .ToDictionaryAsync(entry => entry.Key, entry => entry.Count, StringComparer.Ordinal, ct);

        var pages = new List<Page>();
        var small = new List<string>();
        var smallCount = 0;
        foreach (var classification in classifications)
        {
            var count = counts.GetValueOrDefault(classification);
            if (count > PageSize)
            {
                for (long from = 0; from < count; from += PageSize)
                {
                    var low = from;
                    var high = from + PageSize >= count ? -1 : from + PageSize;
                    pages.Add(new Page(() => Bulk.Inject<object>(0)
                        .Union<Vertex>(__.V().Has("Instance", "ClassificationId", classification).Range<Vertex>(low, high))
                        .Not(Archived())));
                }

                continue;
            }

            if (small.Count == UnionChunkSize || smallCount + count > PageSize)
                AddSmall();
            small.Add(classification);
            smallCount += count;
        }

        AddSmall();
        return pages;

        void AddSmall()
        {
            if (small.Count == 0)
                return;

            var chunk = small.ToArray();
            pages.Add(new Page(() => OfClassifications(chunk, Bulk).Single()));
            small.Clear();
            smallCount = 0;
        }
    }

    /// <inheritdoc />
    public Task<GraphPart> GetGraphPart(
        Guid useCaseId, IReadOnlyCollection<string> ids, IReadOnlyCollection<string> classificationIds, CancellationToken ct = default) =>
        ConcurrentDeletes.Read(() => GetGraphPartOnce(useCaseId, ids, classificationIds, ct), ct);

    private async Task<GraphPart> GetGraphPartOnce(
        Guid useCaseId, IReadOnlyCollection<string> ids, IReadOnlyCollection<string> classificationIds, CancellationToken ct)
    {
        var classifications = classificationIds.Distinct().ToArray();
        if (classifications.Length == 0 || ids.Count == 0)
            return GraphPart.Empty;

        var wanted = (await HeldBy(useCaseId, ids, ct)).ToArray();
        if (wanted.Length == 0)
            return GraphPart.Empty;

        var instances = new List<Instance>();
        // An edge between two of the instances is read at both ends.
        var seen = new HashSet<InstanceRelation>();
        var candidates = new List<InstanceRelation>();

        var chunks = await InTurns(wanted.Chunk(UnionChunkSize), chunk => g.Inject<object>(0)
            .Union<Vertex>(chunk.Select(id => (ITraversal)__.V().Has("Instance", "Id", id)).ToArray())
            .Has("ClassificationId", P.Within(classifications))
            .Not(Archived())
            .Project<object>("Id", "Name", "ClassificationId", "Version", "Out", "In")
            .By(StringOf("Id"))
            .By(StringOf("Name"))
            .By(StringOf("ClassificationId"))
            .By(VersionOf())
            .By(OutgoingEdges())
            .By(__.InE().Project<object>("PredicateUri", "SubjectId")
                .By(T.Label)
                .By(__.OutV().Values<object>("Id"))
                .Select<object>(Column.Values)
                .Fold())
            .Select<object>(Column.Values)
            .Promise(t => t.ToList(), ct), ct);

        foreach (var rows in chunks)
        {
            foreach (var row in rows.OfType<IList>())
            {
                var instance = InstanceOf(row);
                instances.Add(instance);
                foreach (var edge in ((IList)row[4]!).OfType<IList>())
                    Add(RelationOf(instance.Id, edge[0], edge[1]));
                foreach (var edge in ((IList)row[5]!).OfType<IList>())
                    Add(RelationOf(edge[1]?.ToString() ?? string.Empty, edge[0], instance.Id));
            }
        }

        // An edge shows where the use case holds both its ends and both are active.
        var ends = await ActiveHeldBy(useCaseId, candidates.SelectMany(relation => new[] { relation.SubjectId, relation.ObjectId }).ToHashSet(StringComparer.Ordinal), ct);
        var relations = candidates.Where(relation => ends.Contains(relation.SubjectId) && ends.Contains(relation.ObjectId)).ToList();

        return new GraphPart(instances, relations);

        void Add(InstanceRelation relation)
        {
            if (seen.Add(relation))
                candidates.Add(relation);
        }
    }

    /// <summary>A property of the vertex as a string, empty when it has none, so that every row has all its columns.</summary>
    private static GraphTraversal<object, object> StringOf(string key) =>
        __.Coalesce<object>(__.Values<object>(key), __.Constant<object>(string.Empty));

    /// <summary>The version of the vertex, 0 when it has none.</summary>
    private static GraphTraversal<object, object> VersionOf() =>
        __.Coalesce<object>(__.Values<object>("Version"), __.Constant<object>(0L));

    /// <summary>
    /// Matches an archived vertex. An archived vertex keeps its edges, so a read leaves out both the
    /// vertex and every edge at it.
    /// </summary>
    private static GraphTraversal<object, object> Archived() => __.Has("Status", InstanceStatus.Archived);

    /// <summary>Matches an edge with an archived end.</summary>
    private static GraphTraversal<object, Vertex> AtArchived() => __.BothV().Has("Status", InstanceStatus.Archived);

    /// <summary>The outgoing edges of the vertex, each as predicate and object ID.</summary>
    private static GraphTraversal<object, IList<ICollection<object>>> OutgoingEdges() =>
        __.OutE().Project<object>("PredicateUri", "ObjectId")
            .By(T.Label)
            .By(__.InV().Values<object>("Id"))
            .Select<object>(Column.Values)
            .Fold();

    /// <summary>The instance of a row whose first columns are ID, name, classification and version.</summary>
    private static Instance InstanceOf(IList row, StringPool? strings = null) => new()
    {
        Id = strings?.Of(row[0]) ?? row[0]?.ToString() ?? string.Empty,
        Name = row[1]?.ToString() ?? string.Empty,
        ClassificationId = strings?.Of(row[2]) ?? row[2]?.ToString() ?? string.Empty,
        Version = Convert.ToInt64(row[3] ?? 0L),
    };

    /// <summary>The relation from a subject by a predicate to an object, as the rows carry them.</summary>
    private static InstanceRelation RelationOf(string subjectId, object? predicateUri, object? objectId, StringPool? strings = null) => new()
    {
        SubjectId = subjectId,
        PredicateUri = strings?.Of(predicateUri) ?? predicateUri?.ToString() ?? string.Empty,
        ObjectId = strings?.Of(objectId) ?? objectId?.ToString() ?? string.Empty,
    };

    /// <summary>
    /// One string per value within a read: a large graph names each predicate, classification and
    /// instance many times, and Gremlin.Net reads every occurrence into a string of its own.
    /// </summary>
    private sealed class StringPool(HashSet<string>? ids = null)
    {
        private readonly Dictionary<string, string> _strings = new(StringComparer.Ordinal);

        /// <summary>The pooled string of <paramref name="value"/>, empty for none. Not thread-safe.</summary>
        public string Of(object? value)
        {
            if (value?.ToString() is not { Length: > 0 } text)
                return string.Empty;

            if (ids is not null && ids.TryGetValue(text, out var id))
                return id;

            if (_strings.TryGetValue(text, out var pooled))
                return pooled;

            _strings[text] = text;
            return text;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<string, int>> CountInstances(
        Guid? useCaseId, IReadOnlyCollection<string> classificationIds, CancellationToken ct = default)
    {
        var classifications = classificationIds.Distinct().ToList();

        return await HeldIn(useCaseId)
            .Where(instance => classifications.Contains(instance.ClassificationId) && instance.Status != InstanceStatus.Archived)
            .GroupBy(instance => instance.ClassificationId)
            .Select(group => new { group.Key, Count = group.Count() })
            .ToDictionaryAsync(entry => entry.Key, entry => entry.Count, StringComparer.Ordinal, ct);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Counted in PostgreSQL from the relations the use case holds whose ends are both active: those
    /// are the edges drawn. Only the counts travel.
    /// </remarks>
    public async Task<IReadOnlyList<ClassLink>> CountRelations(
        Guid useCaseId, IReadOnlyCollection<string> classificationIds, CancellationToken ct = default)
    {
        var classifications = classificationIds.Distinct().ToArray();
        if (classifications.Length == 0)
            return [];

        var counts = await (
                from relation in dbContext.RelationMemberships.AsNoTracking()
                where relation.UseCaseId == useCaseId
                join subject in dbContext.InstanceMetadata.AsNoTracking() on relation.SubjectId equals subject.Id
                join target in dbContext.InstanceMetadata.AsNoTracking() on relation.ObjectId equals target.Id
                where subject.Status != InstanceStatus.Archived && target.Status != InstanceStatus.Archived
                    && classifications.Contains(subject.ClassificationId) && classifications.Contains(target.ClassificationId)
                group relation by new { Subject = subject.ClassificationId, relation.PredicateUri, Object = target.ClassificationId } into link
                select new { link.Key.Subject, link.Key.PredicateUri, link.Key.Object, Count = link.Count() })
            .ToListAsync(ct);

        return counts.Select(link => new ClassLink(link.Subject, link.PredicateUri, link.Object, link.Count)).ToList();
    }

    /// <inheritdoc />
    public Task<Neighbourhood?> GetNeighbourhood(
        Guid useCaseId, string id, IReadOnlyCollection<string> classificationIds, int limit, CancellationToken ct = default) =>
        ConcurrentDeletes.Read(() => GetNeighbourhoodOnce(useCaseId, id, classificationIds, limit, ct), ct);

    private async Task<Neighbourhood?> GetNeighbourhoodOnce(
        Guid useCaseId, string id, IReadOnlyCollection<string> classificationIds, int limit, CancellationToken ct)
    {
        var classifications = classificationIds.Distinct().ToArray();
        if ((await HeldBy(useCaseId, [id], ct)).Count == 0)
            return null;

        var center = (await g.V().Has("Instance", "Id", id).ElementMap<object>().Promise(t => t.ToList(), ct))
            .Where(vertex => vertex is not null)
            .Select(vertex => MapVertexToInstance(vertex!))
            .FirstOrDefault();
        if (center is null || !classifications.Contains(center.ClassificationId) || center.Status == InstanceStatus.Archived)
            return null;

        var rows = await g.V().Has("Instance", "Id", id)
            .BothE().As("e")
            .OtherV().Has("ClassificationId", P.Within(classifications)).Not(Archived()).As("n")
            .Select<object>("e", "n")
            .By(__.Project<object>("SubjectId", "PredicateUri", "ObjectId")
                .By(__.OutV().Values<object>("Id"))
                .By(T.Label)
                .By(__.InV().Values<object>("Id")))
            .By(__.ElementMap<object>())
            .Promise(t => t.ToList(), ct);

        var neighbours = new Dictionary<string, Instance>(StringComparer.Ordinal);
        var relations = new List<(InstanceRelation Relation, string NeighbourId)>();

        // Maps nested in a select arrive keyed by object.
        var parsed = rows.OfType<IDictionary>()
            .Select(row => (
                Relation: MapEdgeToRelation(Entries(row["e"]!).ToDictionary(entry => entry.Key.ToString()!, entry => entry.Value)),
                Neighbour: MapVertexToInstance(Entries(row["n"]!))))
            .ToList();
        var held = await HeldBy(useCaseId, parsed.Select(entry => entry.Neighbour.Id).ToHashSet(StringComparer.Ordinal), ct);

        foreach (var (relation, neighbour) in parsed)
        {
            // A neighbour only another use case holds.
            if (!held.Contains(neighbour.Id))
                continue;

            // A relation to itself is kept, but the instance is not its own neighbour.
            if (neighbour.Id != id)
                neighbours.TryAdd(neighbour.Id, neighbour);
            relations.Add((relation, neighbour.Id));
        }

        // The same neighbours for the same graph, whichever order ArcadeDB returns them in.
        var kept = neighbours.Values
            .OrderBy(neighbour => neighbour.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(neighbour => neighbour.Id, StringComparer.Ordinal)
            .Take(Math.Max(limit, 0))
            .ToList();
        var keptIds = kept.Select(neighbour => neighbour.Id).ToHashSet(StringComparer.Ordinal);
        keptIds.Add(id);

        var keptRelations = relations
            .Where(entry => keptIds.Contains(entry.NeighbourId))
            .Select(entry => entry.Relation)
            .ToList();

        center.Relations = keptRelations;
        foreach (var neighbour in kept)
            neighbour.Relations = keptRelations.Where(r => r.SubjectId == neighbour.Id || r.ObjectId == neighbour.Id).ToList();

        return new Neighbourhood(center, kept, keptRelations, neighbours.Count);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Instance>> SearchInstances(
        Guid useCaseId, IReadOnlyCollection<string> classificationIds, string text, int take, CancellationToken ct = default)
    {
        var classifications = classificationIds.Distinct().ToList();
        var trimmed = text.Trim();
        var lowered = trimmed.ToLowerInvariant();
        if (classifications.Count == 0 || lowered.Length == 0)
            return [];

        return await HeldIn(useCaseId)
            .Where(instance => classifications.Contains(instance.ClassificationId)
                && instance.Status != InstanceStatus.Archived
                && (instance.Id == trimmed || instance.Name.ToLower().Contains(lowered)))
            .OrderBy(instance => instance.Name)
            .ThenBy(instance => instance.Id)
            .Take(take)
            .Select(instance => new Instance
            {
                Id = instance.Id,
                Name = instance.Name,
                ClassificationId = instance.ClassificationId,
                Version = instance.Version,
                Status = instance.Status,
            })
            .ToListAsync(ct);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<InstanceMetaData>> GetArchived(
        Guid useCaseId, IReadOnlyCollection<string> classificationIds, int take, CancellationToken ct = default)
    {
        var classifications = classificationIds.Distinct().ToList();
        if (classifications.Count == 0)
            return [];

        return await HeldIn(useCaseId)
            .Where(instance => classifications.Contains(instance.ClassificationId) && instance.Status == InstanceStatus.Archived)
            .OrderByDescending(instance => instance.ArchivedAt)
            .ThenBy(instance => instance.Id)
            .Take(take)
            .ToListAsync(ct);
    }

    /// <summary>The metadata rows of the instances a use case holds; all of them without one.</summary>
    private IQueryable<InstanceMetaData> HeldIn(Guid? useCaseId) =>
        useCaseId is null
            ? dbContext.InstanceMetadata.AsNoTracking()
            : dbContext.InstanceMetadata.AsNoTracking()
                .Where(instance => dbContext.InstanceMemberships.Any(member => member.InstanceId == instance.Id && member.UseCaseId == useCaseId));

    /// <summary>The active instances a use case holds, read as a stream into one set.</summary>
    private async Task<HashSet<string>> ActiveMembers(Guid useCaseId, CancellationToken ct)
    {
        var members = new HashSet<string>(StringComparer.Ordinal);
        var ids = from member in dbContext.InstanceMemberships.AsNoTracking()
                  where member.UseCaseId == useCaseId
                  join instance in dbContext.InstanceMetadata.AsNoTracking() on member.InstanceId equals instance.Id
                  where instance.Status != InstanceStatus.Archived
                  select member.InstanceId;

        await foreach (var id in ids.AsAsyncEnumerable().WithCancellation(ct))
            members.Add(id);

        return members;
    }

    /// <inheritdoc />
    public async Task<IReadOnlySet<string>> HeldBy(Guid useCaseId, IReadOnlyCollection<string> ids, CancellationToken ct = default)
    {
        var held = new HashSet<string>(StringComparer.Ordinal);
        foreach (var chunk in ids.Distinct(StringComparer.Ordinal).Chunk(MetadataChunkSize))
        {
            held.UnionWith(await dbContext.InstanceMemberships
                .AsNoTracking()
                .Where(member => member.UseCaseId == useCaseId && EF.Parameter(chunk).Contains(member.InstanceId))
                .Select(member => member.InstanceId)
                .ToListAsync(ct));
        }

        return held;
    }

    /// <summary>The active instances among <paramref name="ids"/> that a use case holds.</summary>
    private async Task<IReadOnlySet<string>> ActiveHeldBy(Guid useCaseId, IReadOnlyCollection<string> ids, CancellationToken ct)
    {
        var held = new HashSet<string>(StringComparer.Ordinal);
        foreach (var chunk in ids.Distinct(StringComparer.Ordinal).Chunk(MetadataChunkSize))
        {
            held.UnionWith(await (
                    from member in dbContext.InstanceMemberships.AsNoTracking()
                    where member.UseCaseId == useCaseId && EF.Parameter(chunk).Contains(member.InstanceId)
                    join instance in dbContext.InstanceMetadata.AsNoTracking() on member.InstanceId equals instance.Id
                    where instance.Status != InstanceStatus.Archived
                    select member.InstanceId)
                .ToListAsync(ct));
        }

        return held;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<string, IReadOnlyDictionary<Guid, long>>> GetMemberships(
        IReadOnlyCollection<string> ids, CancellationToken ct = default)
    {
        var result = new Dictionary<string, Dictionary<Guid, long>>(StringComparer.Ordinal);
        foreach (var chunk in ids.Distinct(StringComparer.Ordinal).Chunk(MetadataChunkSize))
        {
            var rows = await dbContext.InstanceMemberships
                .AsNoTracking()
                .Where(member => EF.Parameter(chunk).Contains(member.InstanceId))
                .ToListAsync(ct);

            foreach (var row in rows)
            {
                if (!result.TryGetValue(row.InstanceId, out var useCases))
                    result[row.InstanceId] = useCases = [];
                useCases[row.UseCaseId] = row.Generation;
            }
        }

        return result.ToDictionary(entry => entry.Key, entry => (IReadOnlyDictionary<Guid, long>)entry.Value, StringComparer.Ordinal);
    }

    /// <inheritdoc />
    public async Task<bool> HoldsAny(Guid useCaseId, CancellationToken ct = default) =>
        await dbContext.InstanceMemberships.AnyAsync(member => member.UseCaseId == useCaseId, ct)
        || await dbContext.RelationMemberships.AnyAsync(member => member.UseCaseId == useCaseId, ct);

    /// <inheritdoc />
    public async Task<long> HighestGeneration(Guid useCaseId, CancellationToken ct = default) => Math.Max(
        await dbContext.InstanceMemberships.Where(member => member.UseCaseId == useCaseId).MaxAsync(member => (long?)member.Generation, ct) ?? 0,
        await dbContext.RelationMemberships.Where(member => member.UseCaseId == useCaseId).MaxAsync(member => (long?)member.Generation, ct) ?? 0);

    /// <inheritdoc />
    /// <remarks>
    /// On PostgreSQL each relation is looked up by the primary key, so a node with thousands of
    /// relations is not read in full for a few of them. On other providers (the tests) the relations
    /// of the subjects are read and matched here.
    /// </remarks>
    public async Task<IReadOnlyList<RelationMembership>> GetRelationMemberships(
        IReadOnlyCollection<(string SubjectId, string PredicateUri, string ObjectId)> relations, CancellationToken ct = default)
    {
        var wanted = relations.ToHashSet();
        var result = new List<RelationMembership>();
        if (dbContext.Database.IsNpgsql())
        {
            foreach (var chunk in wanted.Chunk(MetadataChunkSize))
            {
                result.AddRange(await dbContext.RelationMemberships
                    .FromSqlRaw(SelectRelationMemberships,
                        TextArray("subjects", chunk.Select(relation => relation.SubjectId)),
                        TextArray("predicates", chunk.Select(relation => relation.PredicateUri)),
                        TextArray("objects", chunk.Select(relation => relation.ObjectId)))
                    .AsNoTracking()
                    .ToListAsync(ct));
            }

            return result;
        }

        foreach (var chunk in wanted.Select(relation => relation.SubjectId).Distinct(StringComparer.Ordinal).Chunk(MetadataChunkSize))
        {
            var rows = await dbContext.RelationMemberships
                .AsNoTracking()
                .Where(member => EF.Parameter(chunk).Contains(member.SubjectId))
                .ToListAsync(ct);

            result.AddRange(rows.Where(row => wanted.Contains((row.SubjectId, row.PredicateUri, row.ObjectId))));
        }

        return result;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> UseCasesHolding(IReadOnlyCollection<string> classificationIds, CancellationToken ct = default)
    {
        var classifications = classificationIds.Distinct().ToList();
        if (classifications.Count == 0)
            return [];

        return await (
                from member in dbContext.InstanceMemberships.AsNoTracking()
                join instance in dbContext.InstanceMetadata.AsNoTracking() on member.InstanceId equals instance.Id
                where classifications.Contains(instance.ClassificationId)
                select member.UseCaseId)
            .Distinct()
            .ToListAsync(ct);
    }

    /// <summary>The entries of a map as Gremlin.Net returns it, whatever its declared key type.</summary>
    private static Dictionary<object, object> Entries(object map)
    {
        var entries = new Dictionary<object, object>();
        foreach (DictionaryEntry entry in (IDictionary)map)
            entries[entry.Key] = entry.Value!;
        return entries;
    }

    /// <summary>
    /// The vertices of the given classifications, one lookup each, in traversals of up to
    /// <see cref="UnionChunkSize"/> lookups: ArcadeDB uses the index for eq, not for within.
    /// </summary>
    private IEnumerable<GraphTraversal<object, Vertex>> OfClassifications(string[] classifications, GraphTraversalSource? source = null) =>
        classifications.Chunk(UnionChunkSize).Select(chunk => (source ?? g).Inject<object>(0).Union<Vertex>(
            chunk.Select(classification => (ITraversal)__.V().Has("Instance", "ClassificationId", classification)).ToArray())
            .Not(Archived()));

    /// <summary>
    /// Runs <paramref name="read"/> on each source, <see cref="ParallelReads"/> at a time, and
    /// returns the results in the order of the sources.
    /// </summary>
    private static async Task<TResult[]> InTurns<TSource, TResult>(
        IEnumerable<TSource> sources, Func<TSource, Task<TResult>> read, CancellationToken ct)
    {
        using var gate = new SemaphoreSlim(ParallelReads);
        return await Task.WhenAll(sources.Select(async source =>
        {
            await gate.WaitAsync(ct);
            try
            {
                return await read(source);
            }
            finally
            {
                gate.Release();
            }
        }));
    }

    /// <summary>
    /// Reads the selected vertices and their outgoing edges, with the edges coming in from outside
    /// the <paramref name="classifications"/> when given, and hands every instance the relations it
    /// is subject or object of.
    /// </summary>
    private Task<IEnumerable<Instance>> ReadInstances<TStart>(
        Func<IEnumerable<GraphTraversal<TStart, Vertex>>> selected,
        string[]? classifications,
        Guid? useCaseId,
        bool withMetadata,
        CancellationToken ct) =>
        ConcurrentDeletes.Read(() => ReadInstancesOnce(selected, classifications, useCaseId, withMetadata, ct), ct);

    private async Task<IEnumerable<Instance>> ReadInstancesOnce<TStart>(
        Func<IEnumerable<GraphTraversal<TStart, Vertex>>> selected,
        string[]? classifications,
        Guid? useCaseId,
        bool withMetadata,
        CancellationToken ct)
    {
        // Without a use case, the whole graph.
        var members = useCaseId is { } useCase ? await ActiveMembers(useCase, ct) : null;
        bool Held(string id) => members is null || members.Contains(id);

        var vertexResults = await InTurns(selected(), vertices => vertices
            .ElementMap<object>()
            .Promise(t => t.ToList(), ct), ct);

        var instances = vertexResults
            .SelectMany(vertices => vertices)
            .Where(v => v is not null)
            .Select(v => MapVertexToInstance(v!))
            .Where(instance => Held(instance.Id))
            .ToList();

        var edgeResults = await InTurns(selected(), vertices => vertices
            .OutE()
            .Project<object>("SubjectId", "PredicateUri", "ObjectId")
            .By(__.OutV().Values<object>("Id"))
            .By(T.Label)
            .By(__.InV().Values<object>("Id"))
            .Promise(t => t.ToList(), ct), ct);

        // Without a use case the instances read are every active one, so an edge to another end is
        // at an archived one.
        var shown = members ?? instances.Select(instance => instance.Id).ToHashSet(StringComparer.Ordinal);
        var allRelations = edgeResults
            .SelectMany(edges => edges)
            .Where(e => e is not null)
            .Select(e => MapEdgeToRelation(e!))
            .Where(relation => shown.Contains(relation.SubjectId) && shown.Contains(relation.ObjectId))
            .ToList();

        if (members is not null && members.Count > instances.Count)
        {
            allRelations.AddRange(await RelationsFromOutside(
                await PagesOf(classifications!, ct), instances.Select(instance => instance.Id).ToHashSet(StringComparer.Ordinal), members, new StringPool(), ct));
        }

        // Each instance gets the relations it is subject or object of, a relation to itself once.
        var relationsById = new Dictionary<string, List<InstanceRelation>>(StringComparer.Ordinal);
        foreach (var relation in allRelations)
        {
            RelationsOf(relation.SubjectId).Add(relation);
            if (relation.ObjectId != relation.SubjectId)
                RelationsOf(relation.ObjectId).Add(relation);
        }

        foreach (var instance in instances)
            instance.Relations = relationsById.TryGetValue(instance.Id, out var relations) ? relations : [];

        if (withMetadata)
        {
            var metadataById = await GetMetadata(instances.Select(instance => instance.Id).ToList(), ct);
            foreach (var instance in instances)
            {
                var metadata = metadataById.GetValueOrDefault(instance.Id)
                    ?? throw new DatabaseException($"Inconsistent data for the instance with id ({instance.Id}).");

                instance.Properties = metadata.Properties;
            }
        }

        return instances;

        List<InstanceRelation> RelationsOf(string id)
        {
            if (!relationsById.TryGetValue(id, out var relations))
                relationsById[id] = relations = [];
            return relations;
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// Neo4j equivalent: InstanceQueryElement.Get(graphClient, id)
    /// Gremlin: g.V().Has("Instance", "Id", id) = "Find the vertex with label Instance and property Id = id"
    ///
    /// For relations:
    /// Neo4j: MATCH (n:Instance)-[r]-(m) WHERE n.Id = $id RETURN r
    /// Gremlin: g.V().Has("Instance", "Id", id).BothE().Project(...)
    /// </remarks>
    public Task<Instance?> GetInstance(string id, CancellationToken ct = default) =>
        ConcurrentDeletes.Read(() => GetInstanceOnce(id, ct), ct);

    private async Task<Instance?> GetInstanceOnce(string id, CancellationToken ct)
    {
        var vertexResults = await g.V().Has("Instance", "Id", id)
            .ElementMap<object>()
            .Promise(t => t.ToList(), ct);

        var instance = vertexResults.Where(v => v is not null).Select(v => MapVertexToInstance(v!)).SingleOrDefault();

        var metadata = await dbContext.InstanceMetadata.FindAsync([id], ct);

        // When both null the node does not exist — valid case, return null
        if (instance == null && metadata == null)
            return null;

        // Only one source has data — inconsistent state
        if (instance == null ^ metadata == null)
            throw new DatabaseException($"Inconsistent data for the instance with id ({id}).");

        // Load relations: BothE() fetches all edges (incoming and and outgoing), except those at an
        // archived instance, this one included.
        var relationResults = await g.V().Has("Instance", "Id", id)
            .BothE()
            .Not(AtArchived())
            .Project<object>("SubjectId", "PredicateUri", "ObjectId")
            .By(__.OutV().Values<object>("Id"))
            .By(T.Label)
            .By(__.InV().Values<object>("Id"))
            .Promise(t => t.ToList(), ct);

        instance!.Relations = relationResults
            .Where(e => e is not null)
            .Select(e => MapEdgeToRelation(e!))
            .ToList();

        instance.Properties = metadata!.Properties;
        instance.Version = metadata.Version;
        instance.Status = metadata.Status;

        return instance;
    }

    /// <inheritdoc />
    /// <remarks>
    /// Neo4j equivalent:
    /// graphClient.Tx.Cypher.Create("(instance:Instance)")
    /// .Set("instance = $instance").WithParam("instance", new { ... })
    ///
    /// Gremlin:
    /// g.AddV("Instance").Property("Id", id).Property("Name", name)...
    /// AddV = "Add Vertex"
    /// .Property() = set a property
    ///
    /// Note: Neo4j provides explicit transactions (BeginTransaction/Commit/Rollback).
    /// Gremlin via ArcadeDB does not expose explicit transaction management through the TinkerPop API.
    /// Individual traversals are atomic.
    /// </remarks>
    public Task CreateInstance(string name, string classificationId, Dictionary<string, string> data, string id) =>
        CreateInstance(name, classificationId, data, id, useCaseId: null);

    /// <inheritdoc />
    public async Task CreateInstance(
        string name,
        string classificationId,
        Dictionary<string, string> data,
        string id,
        Guid? useCaseId)
    {
        var vertexCreated = false;
        try
        {
            await g.AddV("Instance")
                .Property("Id", id)
                .Property("Name", name)
                .Property("ClassificationId", classificationId)
                .Promise(t => t.Iterate());
            vertexCreated = true;

            dbContext.Add(new InstanceMetaData
            {
                Id = id,
                Name = name,
                ClassificationId = classificationId,
                Properties = data,
            });
            if (useCaseId is { } useCase)
                dbContext.Add(new InstanceMembership { InstanceId = id, UseCaseId = useCase });
            await dbContext.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            if (vertexCreated)
            {
                // Compensating action: remove the graph vertex so the two stores stay in sync.
                try { await g.V().Has("Instance", "Id", id).Drop().Promise(t => t.Iterate()); }
                catch { /* best-effort; inconsistency will be surfaced on next read */ }
            }
            throw new DatabaseException("Something went wrong in a database interaction. The graph change has been rolled back.", ex);
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// Creates a new instance with a generated Id.
    /// Generates a new GUID for the instance Id, delegates to CreateInstance(name, classificationId, data, id),
    /// and returns the generated Id.
    /// </remarks>
    public async Task<string> CreateInstance(string name, string classificationId, Dictionary<string, string> data)
    {
        var id = Guid.NewGuid().ToString();
        await CreateInstance(name, classificationId, data, id);
        return id;
    }

    /// <inheritdoc />
    /// <remarks>
    /// Neo4j equivalent:
    /// graphClient.Tx.Cypher.Match("(instance:Instance)")
    /// .Where(instance => instance.Id == id)
    /// .Set("instance.Name = $name")
    ///
    /// Gremlin:
    /// g.V().Has("Instance", "Id", id).Property("Name", name)
    /// = "Find the vertex and set the Name property to the new value"
    /// </remarks>
    public async Task UpdateInstance(string id, string name, Dictionary<string, string> data)
    {
        string? previousName = null;
        var graphUpdated = false;
        try
        {
            var instanceMetadata = await dbContext.InstanceMetadata.FirstOrDefaultAsync(x => x.Id == id)
                ?? throw new NotFoundException(typeof(InstanceMetaData), id);

            previousName = instanceMetadata.Name;

            await g.V().Has("Instance", "Id", id)
                .Property("Name", name)
                .Promise(t => t.Iterate());
            graphUpdated = true;

            var newProperties = new Dictionary<string, string>(instanceMetadata.Properties);
            foreach (var property in data)
                newProperties[property.Key] = property.Value;

            instanceMetadata.Properties = newProperties;
            instanceMetadata.Name = name;

            await dbContext.SaveChangesAsync();
        }
        catch (NotFoundException)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (graphUpdated && previousName != null)
            {
                // Compensating action: restore the previous name in the graph.
                try { await g.V().Has("Instance", "Id", id).Property("Name", previousName).Promise(t => t.Iterate()); }
                catch { /* best-effort; inconsistency will be surfaced on next read */ }
            }
            throw new DatabaseException("Something went wrong in a database interaction. The graph change has been rolled back.", ex);
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// Neo4j equivalent:
    /// graphClient.Cypher.Match("(instance:Instance)")
    /// .Where(instance => instance.Id == id).DetachDelete("instance")
    /// DetachDelete = delete the node and all its edges
    ///
    /// Gremlin:
    /// g.V().Has("Instance", "Id", id).Drop()
    /// Drop() deletes the vertex AND all connected edges automatically.
    /// </remarks>
    public async Task DeleteInstance(string id)
    {
        var vertexResults = await g.V().Has("Instance", "Id", id)
            .ElementMap<object>()
            .Promise(t => t.ToList());

        if (!vertexResults.Any())
            throw new NotFoundException(typeof(Instance), id);

        var metadata = dbContext.InstanceMetadata.FirstOrDefault(i => i.Id == id);
        var metadataDeleted = false;
        try
        {
            // Delete relational row first (cheaper to retry/roll back)
            if (metadata != null)
            {
                dbContext.InstanceMetadata.Remove(metadata);
                await dbContext.SaveChangesAsync();
                metadataDeleted = true;
            }

            await DeleteMembershipsOf([id], CancellationToken.None);

            // Drop the graph vertex and all connected edges
            await g.V().Has("Instance", "Id", id)
                .Drop()
                .Promise(t => t.Iterate());
        }
        catch (Exception ex)
        {
            if (metadataDeleted && metadata != null)
            {
                // Compensating action: restore the deleted PG row so the two stores stay in sync.
                try { dbContext.InstanceMetadata.Add(metadata); await dbContext.SaveChangesAsync(); }
                catch { /* best-effort; inconsistency will be surfaced on next read */ }
            }
            throw new DatabaseException("Failed to delete instance. Changes have been rolled back.", ex);
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// Both stores are searched, because an interrupted write can leave an instance in only one. The
    /// vertices are dropped before the metadata rows, so a retry after a failure still finds the rows
    /// and the use cases to announce the deletions in. The rows are deleted through the DbContext, so
    /// a surrounding transaction holds them until it commits.
    /// </remarks>
    public async Task<IReadOnlyList<DeletedInstance>> DeleteInstancesByClassificationIds(IEnumerable<string> classificationIds)
    {
        var ids = classificationIds?.Where(id => !string.IsNullOrEmpty(id)).Distinct().ToList() ?? [];

        // Instance ID -> the use cases that held it; a vertex without a metadata row has none.
        var deleted = new Dictionary<string, IReadOnlySet<Guid>>(StringComparer.Ordinal);

        foreach (var chunk in ids.Chunk(IdChunkSize))
        {
            var metadata = await dbContext.InstanceMetadata
                .AsNoTracking()
                .Where(m => chunk.Contains(m.ClassificationId))
                .Select(m => m.Id)
                .ToListAsync();
            var memberships = await GetMemberships(metadata);

            try
            {
                // One traversal: Aggregate collects the IDs of all matching vertices before Drop()
                // removes them together with all connected edges; Cap returns what was collected.
                IEnumerable<object>? vertexIds = null;
                await ConcurrentDeletes.Delete(async () => vertexIds = await g.V().Has("Instance", "ClassificationId", P.Within(chunk.Cast<object>().ToArray()))
                    .Aggregate("deleted").By("Id")
                    .Drop()
                    .Cap<IEnumerable<object>>("deleted")
                    .Promise(t => t.Next()));

                foreach (var vertexId in vertexIds ?? [])
                {
                    if (vertexId?.ToString() is { Length: > 0 } id)
                        deleted.TryAdd(id, new HashSet<Guid>());
                }

                if (metadata.Count > 0)
                {
                    await DeleteMembershipsOf(metadata, CancellationToken.None);
                    await dbContext.InstanceMetadata
                        .Where(m => chunk.Contains(m.ClassificationId))
                        .ExecuteDeleteAsync();
                }
            }
            catch (Exception ex)
            {
                throw new DatabaseException("Failed to delete instances by classification IDs.", ex);
            }

            foreach (var id in metadata)
                deleted[id] = memberships.GetValueOrDefault(id)?.Keys.ToHashSet() ?? new HashSet<Guid>();
        }

        return deleted
            .SelectMany(entry => entry.Value.Count == 0
                ? [new DeletedInstance(entry.Key, null)]
                : entry.Value.Select(useCase => new DeletedInstance(entry.Key, useCase)))
            .ToList();
    }

    /// <inheritdoc />
    /// <remarks>
    /// The vertices are dropped before the rows, so a retry after a failure still finds the
    /// memberships. The relations the use case holds at the instances that stay are left to
    /// <see cref="DeleteRelationsOfUseCase"/>; those at the deleted ones go with them.
    /// </remarks>
    public async Task<UseCaseRemoval> DeleteInstancesOfUseCase(Guid useCaseId, long? below, int count, CancellationToken ct = default)
    {
        var ids = await HeldBelow(dbContext.InstanceMemberships.AsNoTracking(), useCaseId, below)
            .OrderBy(member => member.InstanceId)
            .Select(member => member.InstanceId)
            .Take(count)
            .ToListAsync(ct);

        if (ids.Count == 0)
            return UseCaseRemoval.None;

        var heldElsewhere = (await dbContext.InstanceMemberships
                .AsNoTracking()
                .Where(member => EF.Parameter(ids).Contains(member.InstanceId) && member.UseCaseId != useCaseId)
                .Select(member => member.InstanceId)
                .ToListAsync(ct))
            .ToHashSet(StringComparer.Ordinal);
        var orphans = ids.Where(id => !heldElsewhere.Contains(id)).ToList();

        try
        {
            if (orphans.Count > 0)
            {
                await ConcurrentDeletes.Delete(() => _writer.DeleteVertices(orphans, ct), ct);
                await DeleteMembershipsOf(orphans, ct);
                await dbContext.InstanceMetadata
                    .Where(m => EF.Parameter(orphans).Contains(m.Id))
                    .ExecuteDeleteAsync(ct);
            }

            await HeldBelow(dbContext.InstanceMemberships, useCaseId, below)
                .Where(member => EF.Parameter(ids).Contains(member.InstanceId))
                .ExecuteDeleteAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new DatabaseException($"Failed to delete instances of use case {useCaseId}.", ex);
        }
        finally
        {
            _writer.Forget();
        }

        return new UseCaseRemoval(ids, orphans);
    }

    /// <inheritdoc />
    public async Task<RelationRemoval> DeleteRelationsOfUseCase(Guid useCaseId, long? below, int count, CancellationToken ct = default)
    {
        var held = await HeldBelow(dbContext.RelationMemberships.AsNoTracking(), useCaseId, below)
            .OrderBy(member => member.SubjectId).ThenBy(member => member.PredicateUri).ThenBy(member => member.ObjectId)
            .Take(count)
            .ToListAsync(ct);

        if (held.Count == 0)
            return new RelationRemoval(0, []);

        var triples = held.Select(member => (member.SubjectId, member.PredicateUri, member.ObjectId)).ToList();
        var heldElsewhere = (await GetRelationMemberships(triples, ct))
            .Where(member => member.UseCaseId != useCaseId)
            .Select(member => (member.SubjectId, member.PredicateUri, member.ObjectId))
            .ToHashSet();
        var doomed = triples.Where(triple => !heldElsewhere.Contains(triple)).ToList();

        try
        {
            if (doomed.Count > 0)
            {
                await ConcurrentDeletes.Delete(() => _writer.DeleteEdges(
                    doomed.Select(triple => new ArcadeDbGraphWriter.Edge(triple.SubjectId, triple.ObjectId, triple.PredicateUri)).ToList(), ct), ct);
            }

            await WriteRelationMemberships(held.Select(member => (member, false)).ToList(), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new DatabaseException($"Failed to delete relations of use case {useCaseId}.", ex);
        }
        finally
        {
            _writer.Forget();
        }

        return new RelationRemoval(held.Count, doomed);
    }

    /// <summary>The instances a use case holds, those in a generation below <paramref name="below"/> if given.</summary>
    private static IQueryable<InstanceMembership> HeldBelow(IQueryable<InstanceMembership> memberships, Guid useCaseId, long? below) =>
        below is { } generation
            ? memberships.Where(member => member.UseCaseId == useCaseId && member.Generation < generation)
            : memberships.Where(member => member.UseCaseId == useCaseId);

    /// <summary>The relations a use case holds, those in a generation below <paramref name="below"/> if given.</summary>
    private static IQueryable<RelationMembership> HeldBelow(IQueryable<RelationMembership> memberships, Guid useCaseId, long? below) =>
        below is { } generation
            ? memberships.Where(member => member.UseCaseId == useCaseId && member.Generation < generation)
            : memberships.Where(member => member.UseCaseId == useCaseId);

    /// <summary>Deletes what any use case holds of the instances and of the relations at them.</summary>
    private async Task DeleteMembershipsOf(IReadOnlyCollection<string> ids, CancellationToken ct)
    {
        foreach (var chunk in ids.Distinct(StringComparer.Ordinal).Chunk(MetadataChunkSize))
        {
            // The in-memory provider of the tests has no ExecuteDelete.
            if (!dbContext.Database.IsRelational())
            {
                dbContext.InstanceMemberships.RemoveRange(dbContext.InstanceMemberships.Where(member => chunk.Contains(member.InstanceId)));
                dbContext.RelationMemberships.RemoveRange(dbContext.RelationMemberships
                    .Where(member => chunk.Contains(member.SubjectId) || chunk.Contains(member.ObjectId)));
                await dbContext.SaveChangesAsync(ct);
                continue;
            }

            await dbContext.InstanceMemberships
                .Where(member => EF.Parameter(chunk).Contains(member.InstanceId))
                .ExecuteDeleteAsync(ct);
            // One deletion per column, so that each can use its index: with an OR across both columns
            // PostgreSQL scans the whole table.
            await dbContext.RelationMemberships
                .Where(member => EF.Parameter(chunk).Contains(member.SubjectId))
                .ExecuteDeleteAsync(ct);
            await dbContext.RelationMemberships
                .Where(member => EF.Parameter(chunk).Contains(member.ObjectId))
                .ExecuteDeleteAsync(ct);
        }
    }

    /// <remarks>
    /// Neo4j equivalent:
    /// MATCH (instance:Instance)-[r]-() WHERE instance.Id = $id DELETE r
    ///
    /// Gremlin:
    /// g.V().Has("Instance", "Id", id).BothE().Drop()
    /// BothE() = all edges (incoming and outgoing), Drop() = delete
    /// </remarks>
    public async Task DeleteRelations(string id)
    {
        var vertexResults = await g.V().Has("Instance", "Id", id)
            .ElementMap<object>()
            .Promise(t => t.ToList());

        if (!vertexResults.Any())
            throw new NotFoundException(typeof(Instance), id);

        await g.V().Has("Instance", "Id", id)
            .BothE()
            .Drop()
            .Promise(t => t.Iterate());
    }

    /// <remarks>
    /// Neo4j equivalent:
    /// MATCH (subject:Instance)-[r]->(object:Instance)
    /// WHERE subject.Id = $subjectId AND object.Id = $objectId DELETE r
    ///
    /// Gremlin:
    /// g.V().Has("Instance", "Id", subjectId)
    /// .OutE(predicateUri) = outgoing edges of that predicate type only

    /// .Where(__.InV().Has("Instance", "Id", objectId)) = those that lead to the target vertex
    /// .Drop() = delete
    /// </remarks>
    public async Task DeleteRelation(string subjectId, string objectId, string predicateUri)
    {
        await g.V().Has("Instance", "Id", subjectId)
            .OutE(predicateUri)
            .Where(__.InV().Has("Instance", "Id", objectId))
            .Drop()
            .Promise(t => t.Iterate());
    }

    /// <inheritdoc />
    /// <remarks>
    /// Neo4j equivalent (uses the APOC plugin):
    /// UNWIND relations AS relation
    /// MATCH (subject), (object) WHERE ...
    /// CALL apoc.merge.relationship(subject, relation.PredicateUri, ...)
    ///
    /// Gremlin:
    /// Coalesce = "Try X first; if not found do Y" (= upsert / idempotent)
    /// - First check if the edge already exists (InE)
    /// - If not, create a new edge (AddE)
    /// AddE = "Add Edge"
    /// </remarks>
    public async Task CreateRelations(params InstanceRelation[] relations)
    {
        foreach (var relation in relations)
        {
            // coalesce: reuse existing edge if present, otherwise create new one (idempotent upsert)
            await g.V().Has("Instance", "Id", relation.SubjectId).As("s")
                .V().Has("Instance", "Id", relation.ObjectId)
                .Coalesce<Edge>(
                    __.InE(relation.PredicateUri).Where(__.OutV().As("s")),
                    __.AddE(relation.PredicateUri).From("s"))
                .Promise(t => t.Iterate());
        }
    }

    /// <inheritdoc />
    public Task<InstanceMetaData?> GetMetadata(string id, CancellationToken ct = default) =>
        dbContext.InstanceMetadata.AsNoTracking().FirstOrDefaultAsync(instance => instance.Id == id, ct);

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<string, InstanceMetaData>> GetMetadata(IReadOnlyCollection<string> ids, CancellationToken ct = default)
    {
        var result = new Dictionary<string, InstanceMetaData>(StringComparer.Ordinal);
        foreach (var chunk in ids.Distinct().Chunk(MetadataChunkSize))
        {
            // One array parameter: EF 10 otherwise sends one parameter per ID, and a statement with
            // thousands of them costs PostgreSQL about 50 ms to plan, even when no row matches.
            var rows = await dbContext.InstanceMetadata
                .AsNoTracking()
                .Where(instance => EF.Parameter(chunk).Contains(instance.Id))
                .ToListAsync(ct);

            foreach (var row in rows)
                result[row.Id] = row;
        }

        return result;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<string, InstanceMetaData>> GetMetadataWithoutValues(IReadOnlyCollection<string> ids, CancellationToken ct = default)
    {
        var result = new Dictionary<string, InstanceMetaData>(StringComparer.Ordinal);
        foreach (var chunk in ids.Distinct().Chunk(MetadataChunkSize))
        {
            var rows = await dbContext.InstanceMetadata
                .AsNoTracking()
                .Where(instance => EF.Parameter(chunk).Contains(instance.Id))
                .Select(instance => new InstanceMetaData
                {
                    Id = instance.Id,
                    Name = instance.Name,
                    ClassificationId = instance.ClassificationId,
                    Version = instance.Version,
                    Status = instance.Status,
                })
                .ToListAsync(ct);

            foreach (var row in rows)
                result[row.Id] = row;
        }

        return result;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<InstanceMetaData>> GetMetadataOfClassifications(
        IReadOnlyCollection<string> classificationIds, CancellationToken ct = default)
    {
        var result = new List<InstanceMetaData>();
        foreach (var chunk in classificationIds.Distinct().Chunk(IdChunkSize))
        {
            result.AddRange(await dbContext.InstanceMetadata
                .AsNoTracking()
                .Where(instance => chunk.Contains(instance.ClassificationId))
                .OrderBy(instance => instance.Id)
                .ToListAsync(ct));
        }

        return result;
    }

    /// <inheritdoc />
    /// <remarks>One lookup per ID: ArcadeDB uses the index for eq, not for within.</remarks>
    public Task<IReadOnlyList<ClassifiedRelation>> GetRelations(IReadOnlyCollection<string> ids, CancellationToken ct = default) =>
        ConcurrentDeletes.Read(() => GetRelationsOnce(ids, ct), ct);

    private async Task<IReadOnlyList<ClassifiedRelation>> GetRelationsOnce(IReadOnlyCollection<string> ids, CancellationToken ct)
    {
        var relations = new List<ClassifiedRelation>();
        var seen = new HashSet<(string, string, string)>();

        foreach (var chunk in ids.Distinct().Chunk(IdChunkSize))
        {
            var rows = await g.Inject<object>(0)
                .Union<Vertex>(chunk.Select(id => (ITraversal)__.V().Has("Instance", "Id", id)).ToArray())
                .BothE()
                .Dedup()
                .Project<object>("SubjectId", "SubjectClassificationId", "PredicateUri", "ObjectId", "ObjectClassificationId")
                .By(__.OutV().Values<object>("Id"))
                .By(__.OutV().Values<object>("ClassificationId"))
                .By(T.Label)
                .By(__.InV().Values<object>("Id"))
                .By(__.InV().Values<object>("ClassificationId"))
                .Promise(t => t.ToList(), ct);

            // An edge between two instances of different chunks comes once per chunk.
            foreach (var row in rows.Where(row => row is not null))
            {
                string Value(string key) => row![key]?.ToString() ?? string.Empty;

                var relation = new ClassifiedRelation(
                    Value("SubjectId"), Value("SubjectClassificationId"), Value("PredicateUri"),
                    Value("ObjectId"), Value("ObjectClassificationId"));
                if (seen.Add((relation.SubjectId, relation.PredicateUri, relation.ObjectId)))
                    relations.Add(relation);
            }
        }

        return relations;
    }

    /// <inheritdoc />
    public InstanceMetaData StageNode(InstanceMetaData? existing, InstanceMetaData state)
    {
        if (_stagedVertexDeletes.Contains(state.Id))
            throw StagedBothWays($"instance {state.Id}");

        if (existing is null)
        {
            existing = state;
            _stagedNew.Add(existing.Id);
        }
        else
        {
            // A name borrowed from a related node survives a state that still carries no name of its
            // own - otherwise every further update would reset it to the placeholder. A name the node
            // had from its own values follows them: without a name value it falls back.
            var keepsBorrowedName = InstanceNaming.IsPlaceholder(state.Name)
                && !InstanceNaming.IsPlaceholder(existing.Name)
                && !InstanceNaming.HasOwnName(existing.Properties);
            if (!keepsBorrowedName)
                existing.Name = state.Name;

            existing.ClassificationId = state.ClassificationId;
            existing.Properties = state.Properties;
            existing.Sources = state.Sources;
            existing.Version = state.Version;
            existing.Status = state.Status;
            existing.ArchivedBy = state.ArchivedBy;
            existing.ArchivedAt = state.ArchivedAt;
            existing.ArchiveCause = state.ArchiveCause;
        }

        _stagedVertices[existing.Id] = StagedVertex.Of(existing);
        _stagedRows[existing.Id] = existing;
        return existing;
    }

    /// <inheritdoc />
    public void StageName(InstanceMetaData instance, string name)
    {
        if (_stagedVertexDeletes.Contains(instance.Id))
            throw StagedBothWays($"instance {instance.Id}");

        instance.Name = name;
        _stagedVertices[instance.Id] = StagedVertex.Of(instance);
        _stagedRows[instance.Id] = instance;
    }

    /// <inheritdoc />
    public void StageMembership(Guid useCaseId, string id, bool holds, long generation = 0)
    {
        if (holds && _stagedVertexDeletes.Contains(id))
            throw StagedBothWays($"instance {id}");

        _stagedMemberships[(useCaseId, id)] = (holds, generation);
        if (holds)
            _stagedHolds.Add(id);
    }

    /// <inheritdoc />
    public void StageRelationMembership(Guid useCaseId, string subjectId, string predicateUri, string objectId, bool holds, long generation = 0) =>
        _stagedRelationMemberships[(useCaseId, subjectId, predicateUri, objectId)] = (holds, generation);

    /// <inheritdoc />
    public void StageRelation(string subjectId, string objectId, string predicateUri)
    {
        if (_stagedEdgeDeletes.Contains((subjectId, objectId, predicateUri)))
            throw StagedBothWays($"relation {subjectId} -{predicateUri}-> {objectId}");

        if (_stagedEdgeKeys.Add((subjectId, objectId, predicateUri)))
            _stagedEdges.Add((subjectId, objectId, predicateUri));
    }

    /// <inheritdoc />
    public void StageDeleteInstance(string id)
    {
        if (_stagedVertices.ContainsKey(id) || _stagedHolds.Contains(id))
            throw StagedBothWays($"instance {id}");

        _stagedVertexDeletes.Add(id);
    }

    /// <inheritdoc />
    public void StageDeleteRelation(string subjectId, string objectId, string predicateUri)
    {
        if (_stagedEdgeKeys.Contains((subjectId, objectId, predicateUri)))
            throw StagedBothWays($"relation {subjectId} -{predicateUri}-> {objectId}");

        _stagedEdgeDeletes.Add((subjectId, objectId, predicateUri));
    }

    /// <inheritdoc />
    /// <remarks>
    /// ArcadeDB first, in bulk through its HTTP API (<see cref="ArcadeDbGraphWriter"/>), then the
    /// metadata: a stored row in a version therefore means the vertex is written in that version.
    /// An interrupted flush leaves vertices without rows; the next state of the node writes both again.
    /// </remarks>
    public async Task FlushStaged(CancellationToken ct = default)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        FlushTimings.Flushes++;
        FlushTimings.VertexCount += _stagedVertices.Count;
        FlushTimings.EdgeCount += _stagedEdges.Count;
        FlushTimings.DeleteCount += _stagedVertexDeletes.Count + _stagedEdgeDeletes.Count;

        // Deletions before upserts; the caller never stages both for the same instance or edge.
        // Deleting a vertex deletes its edges.
        // Kept apart from the graph reads of this process, see ConcurrentDeletes.
        if (_stagedEdgeDeletes.Count > 0 || _stagedVertexDeletes.Count > 0)
        {
            await ConcurrentDeletes.Delete(async () =>
            {
                await _writer.DeleteEdges(_stagedEdgeDeletes.Select(edge => new ArcadeDbGraphWriter.Edge(edge.SubjectId, edge.ObjectId, edge.PredicateUri)).ToList(), ct);
                await _writer.DeleteVertices(_stagedVertexDeletes.ToList(), ct);
            }, ct);
        }
        FlushTimings.Deletions += timer.Elapsed;
        timer.Restart();

        // Vertices before edges, so an edge finds the vertices staged with it.
        var created = await _writer.WriteVertices(_stagedVertices
            .Select(entry => new ArcadeDbGraphWriter.Vertex(
                entry.Key, entry.Value.ClassificationId, entry.Value.Name, entry.Value.Status, entry.Value.Version, _stagedNew.Contains(entry.Key)))
            .ToList(), ct);
        FlushTimings.Vertices += timer.Elapsed;
        timer.Restart();

        await _writer.WriteEdges(_stagedEdges.Select(edge => new ArcadeDbGraphWriter.Edge(edge.SubjectId, edge.ObjectId, edge.PredicateUri)).ToList(), created, ct);
        FlushTimings.Edges += timer.Elapsed;
        timer.Restart();

        await WriteStagedMetadata(ct);
        if (_stagedVertexDeletes.Count > 0)
            await DeleteMembershipsOf(_stagedVertexDeletes, ct);
        foreach (var chunk in _stagedVertexDeletes.Chunk(MetadataChunkSize))
        {
            await dbContext.InstanceMetadata
                .Where(m => chunk.Contains(m.Id))
                .ExecuteDeleteAsync(ct);
        }

        await WriteMemberships(_stagedMemberships
            .Select(entry => (new InstanceMembership { InstanceId = entry.Key.Id, UseCaseId = entry.Key.UseCaseId, Generation = entry.Value.Generation }, entry.Value.Holds))
            .ToList(), ct);
        await WriteRelationMemberships(_stagedRelationMemberships
            .Select(entry => (new RelationMembership
            {
                UseCaseId = entry.Key.UseCaseId,
                SubjectId = entry.Key.SubjectId,
                PredicateUri = entry.Key.PredicateUri,
                ObjectId = entry.Key.ObjectId,
                Generation = entry.Value.Generation,
            }, entry.Value.Holds))
            .ToList(), ct);

        FlushTimings.Postgres += timer.Elapsed;
        FlushTimings.Lookups = _writer.LookupTime;
        FlushTimings.EdgeReads = _writer.EdgeReadTime;
        DiscardStaged();
    }

    /// <summary>
    /// Writes the staged metadata rows: on PostgreSQL in one statement per few thousand rows, on
    /// other providers (the tests) through the change tracker.
    /// </summary>
    private async Task WriteStagedMetadata(CancellationToken ct)
    {
        if (_stagedRows.Count == 0)
            return;

        if (!dbContext.Database.IsNpgsql())
        {
            foreach (var row in _stagedRows.Values)
            {
                var stored = await dbContext.InstanceMetadata.FindAsync([row.Id], ct);
                if (stored is null)
                    dbContext.InstanceMetadata.Add(row);
                else if (!ReferenceEquals(stored, row))
                    dbContext.Entry(stored).CurrentValues.SetValues(row);
            }

            await dbContext.SaveChangesAsync(ct);
            return;
        }

        foreach (var chunk in _stagedRows.Values.Chunk(MetadataChunkSize))
        {
            await dbContext.Database.ExecuteSqlRawAsync(UpsertMetadata,
            [
                TextArray("ids", chunk.Select(row => row.Id)),
                TextArray("names", chunk.Select(row => row.Name)),
                TextArray("classes", chunk.Select(row => row.ClassificationId)),
                TextArray("properties", chunk.Select(row => JsonConvert.SerializeObject(row.Properties))),
                TextArray("sources", chunk.Select(row => JsonConvert.SerializeObject(row.Sources))),
                new NpgsqlParameter("versions", NpgsqlDbType.Array | NpgsqlDbType.Bigint) { Value = chunk.Select(row => row.Version).ToArray() },
                TextArray("statuses", chunk.Select(row => row.Status), NpgsqlDbType.Varchar),
                TextArray("archivedBy", chunk.Select(row => row.ArchivedBy)),
                new NpgsqlParameter("archivedAt", NpgsqlDbType.Array | NpgsqlDbType.TimestampTz)
                {
                    Value = chunk.Select(row => row.ArchivedAt?.UtcDateTime).ToArray(),
                },
                TextArray("causes", chunk.Select(row => row.ArchiveCause)),
            ], ct);
        }
    }

    /// <summary>
    /// Adds or moves the memberships of nodes that hold and removes those that let go: on PostgreSQL
    /// in one statement per few thousand, on other providers (the tests) through the change tracker.
    /// </summary>
    private async Task WriteMemberships(IReadOnlyList<(InstanceMembership Member, bool Holds)> memberships, CancellationToken ct)
    {
        if (memberships.Count == 0)
            return;

        if (!dbContext.Database.IsNpgsql())
        {
            foreach (var (member, holds) in memberships)
            {
                var stored = await dbContext.InstanceMemberships.FindAsync([member.InstanceId, member.UseCaseId], ct);
                if (holds && stored is null)
                    dbContext.InstanceMemberships.Add(member);
                else if (holds)
                    stored!.Generation = member.Generation;
                else if (stored is not null)
                    dbContext.InstanceMemberships.Remove(stored);
            }

            await dbContext.SaveChangesAsync(ct);
            return;
        }

        foreach (var useCase in memberships.Where(entry => !entry.Holds).GroupBy(entry => entry.Member.UseCaseId))
        {
            foreach (var chunk in useCase.Chunk(MetadataChunkSize))
            {
                await dbContext.Database.ExecuteSqlRawAsync(DeleteMemberships,
                [
                    UseCase(useCase.Key),
                    TextArray("ids", chunk.Select(entry => entry.Member.InstanceId)),
                ], ct);
            }
        }

        foreach (var chunk in memberships.Where(entry => entry.Holds).Chunk(MetadataChunkSize))
        {
            await dbContext.Database.ExecuteSqlRawAsync(UpsertMemberships,
            [
                TextArray("ids", chunk.Select(entry => entry.Member.InstanceId)),
                UseCases(chunk.Select(entry => entry.Member.UseCaseId)),
                Generations(chunk.Select(entry => entry.Member.Generation)),
            ], ct);
        }
    }

    /// <summary>
    /// Adds or moves the memberships of relations that hold and removes those that let go: on
    /// PostgreSQL in one statement per few thousand, on other providers (the tests) through the change
    /// tracker.
    /// </summary>
    private async Task WriteRelationMemberships(IReadOnlyList<(RelationMembership Relation, bool Holds)> memberships, CancellationToken ct)
    {
        if (memberships.Count == 0)
            return;

        if (!dbContext.Database.IsNpgsql())
        {
            foreach (var (relation, holds) in memberships)
            {
                var stored = await dbContext.RelationMemberships.FindAsync(
                    [relation.SubjectId, relation.PredicateUri, relation.ObjectId, relation.UseCaseId], ct);
                if (holds && stored is null)
                    dbContext.RelationMemberships.Add(relation);
                else if (holds)
                    stored!.Generation = relation.Generation;
                else if (stored is not null)
                    dbContext.RelationMemberships.Remove(stored);
            }

            await dbContext.SaveChangesAsync(ct);
            return;
        }

        foreach (var useCase in memberships.Where(entry => !entry.Holds).GroupBy(entry => entry.Relation.UseCaseId))
        {
            foreach (var chunk in useCase.Chunk(MetadataChunkSize))
            {
                await dbContext.Database.ExecuteSqlRawAsync(DeleteRelationMemberships,
                [
                    UseCase(useCase.Key),
                    TextArray("subjects", chunk.Select(entry => entry.Relation.SubjectId)),
                    TextArray("predicates", chunk.Select(entry => entry.Relation.PredicateUri)),
                    TextArray("objects", chunk.Select(entry => entry.Relation.ObjectId)),
                ], ct);
            }
        }

        foreach (var chunk in memberships.Where(entry => entry.Holds).Chunk(MetadataChunkSize))
        {
            await dbContext.Database.ExecuteSqlRawAsync(UpsertRelationMemberships,
            [
                TextArray("subjects", chunk.Select(entry => entry.Relation.SubjectId)),
                TextArray("predicates", chunk.Select(entry => entry.Relation.PredicateUri)),
                TextArray("objects", chunk.Select(entry => entry.Relation.ObjectId)),
                UseCases(chunk.Select(entry => entry.Relation.UseCaseId)),
                Generations(chunk.Select(entry => entry.Relation.Generation)),
            ], ct);
        }
    }

    private static NpgsqlParameter UseCase(Guid useCaseId) =>
        new("useCase", NpgsqlDbType.Uuid) { Value = useCaseId };

    private static NpgsqlParameter TextArray(string name, IEnumerable<string?> values, NpgsqlDbType type = NpgsqlDbType.Text) =>
        new(name, NpgsqlDbType.Array | type) { Value = values.ToArray() };

    private static NpgsqlParameter UseCases(IEnumerable<Guid> values) =>
        new("useCases", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = values.ToArray() };

    private static NpgsqlParameter Generations(IEnumerable<long> values) =>
        new("generations", NpgsqlDbType.Array | NpgsqlDbType.Bigint) { Value = values.ToArray() };

    /// <inheritdoc />
    public void DiscardStaged()
    {
        _writer.Forget();
        _stagedVertices.Clear();
        _stagedRows.Clear();
        _stagedNew.Clear();
        _stagedEdges.Clear();
        _stagedEdgeKeys.Clear();
        _stagedVertexDeletes.Clear();
        _stagedEdgeDeletes.Clear();
        _stagedMemberships.Clear();
        _stagedRelationMemberships.Clear();
        _stagedHolds.Clear();

        // Written or dropped: either way nothing tracked is meant to carry over. Staged metadata the
        // caller keeps is attached again when it is staged the next time.
        dbContext.ChangeTracker.Clear();
    }

    // ── Private helpers ────────────────────────────────────────────────────────

    /// <summary>What a flush writes onto a vertex.</summary>
    private sealed record StagedVertex(string ClassificationId, string Name, string Status, long Version)
    {
        public static StagedVertex Of(InstanceMetaData instance) =>
            new(instance.ClassificationId, instance.Name, instance.Status, instance.Version);
    }

    /// <summary>
    /// A flush writes the deletions before the upserts, so staging both for the same element would
    /// lose their order. The caller flushes in between.
    /// </summary>
    private static InvalidOperationException StagedBothWays(string element) =>
        new($"The {element} is staged for both writing and deleting. Flush in between.");

    /// <summary>
    /// Maps a vertex ElementMap result to an <see cref="Instance"/>.
    ///
    /// ElementMap returns a dictionary where keys are either system keys (T.Id, T.Label)
    /// or plain strings ("Name", "Id"). We only read the string keys (our own properties).
    /// </summary>
    private static Instance MapVertexToInstance(IDictionary<object, object> vertex)
    {
        var status = GetStringValue(vertex, "Status");
        return new Instance
        {
            Id = GetStringValue(vertex, "Id"),
            Name = GetStringValue(vertex, "Name"),
            ClassificationId = GetStringValue(vertex, "ClassificationId"),
            Version = vertex.TryGetValue("Version", out var version) && version is not null ? Convert.ToInt64(version) : 0,
            Status = status.Length == 0 ? InstanceStatus.Active : status,
        };
    }

    /// <summary>
    /// Maps a Project result (from a BothE projection) to an <see cref="InstanceRelation"/>.
    /// </summary>
    private static InstanceRelation MapEdgeToRelation(IDictionary<string, object> edge)
    {
        return new InstanceRelation
        {
            SubjectId = edge.TryGetValue("SubjectId", out var subj) ? subj?.ToString() ?? string.Empty : string.Empty,
            PredicateUri = edge.TryGetValue("PredicateUri", out var pred) ? pred?.ToString() ?? string.Empty : string.Empty,
            ObjectId = edge.TryGetValue("ObjectId", out var obj) ? obj?.ToString() ?? string.Empty : string.Empty,
        };
    }

    /// <summary>
    /// Helper method: reads a string value from an ElementMap dictionary.
    /// </summary>
    private static string GetStringValue(IDictionary<object, object> dict, string key)
    {
        return dict.TryGetValue(key, out var val) ? val?.ToString() ?? string.Empty : string.Empty;
    }
}