// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Gaeco.Instance.Infrastructure.Exceptions;

namespace Gaeco.Instance.Infrastructure.Repositories;

/// <summary>
/// Writes staged vertices and edges to ArcadeDB in bulk, as SQL over its HTTP API, each step in
/// transactions of up to a thousand elements.
/// </summary>
/// <remarks>
/// Gremlin writes one element per traversal step, and its check whether an edge exists
/// (<c>coalesce(inE().where(outV().as('s')), addE())</c>) costs more than the write: about
/// 1.5 ms per edge. SQL reaches the vertices by their record ids (RIDs), which are looked up by
/// <c>Id IN [...]</c> (the unique index, about 0.05 ms per ID) and kept until <see cref="Forget"/>,
/// i.e. for one flush: a vertex deleted meanwhile by someone else would leave its RID behind. Edges that exist already are found by reading the outgoing edges of
/// their subjects once, rather than by <c>CREATE EDGE … IF NOT EXISTS</c> per edge, which walks the
/// edge list of the subject every time.
/// </remarks>
internal sealed partial class ArcadeDbGraphWriter(ArcadeDbHttp arcade)
{
    /// <summary>How many IDs one lookup carries.</summary>
    private const int LookupChunkSize = 1000;

    /// <summary>How many lookups run at once; ArcadeDB answers them in parallel.</summary>
    private const int ParallelLookups = 4;

    /// <summary>How many vertices or edges one transaction writes or deletes.</summary>
    private const int WriteChunkSize = 1000;

    /// <summary>How many subjects one read of outgoing edges starts from.</summary>
    private const int EdgeReadChunkSize = 500;

    /// <summary>The edge types known to exist, by predicate URI. Gremlin creates them on the fly, SQL does not.</summary>
    private static readonly ConcurrentDictionary<string, bool> KnownEdgeTypes = new(StringComparer.Ordinal);

    // Instance ID -> RID of the vertices known to exist.
    private readonly Dictionary<string, string> _rids = new(StringComparer.Ordinal);

    /// <summary>Time spent looking up RIDs since the writer was made.</summary>
    public TimeSpan LookupTime { get; private set; }

    /// <summary>Time spent reading the edges that exist already since the writer was made.</summary>
    public TimeSpan EdgeReadTime { get; private set; }

    /// <summary>Forgets the RIDs looked up, e.g. at the end of a flush.</summary>
    public void Forget() => _rids.Clear();

    /// <summary>A vertex to write: its properties, and whether its metadata said it is new.</summary>
    public sealed record Vertex(string Id, string ClassificationId, string Name, string Status, long Version, bool New);

    /// <summary>An edge from <paramref name="SubjectId"/> to <paramref name="ObjectId"/> of the type <paramref name="PredicateUri"/>.</summary>
    public readonly record struct Edge(string SubjectId, string ObjectId, string PredicateUri);

    /// <summary>Deletes the edges that exist; the others are passed over.</summary>
    public async Task DeleteEdges(IReadOnlyCollection<Edge> edges, CancellationToken ct)
    {
        if (edges.Count == 0)
            return;

        await Resolve(edges.SelectMany(edge => new[] { edge.SubjectId, edge.ObjectId }), ct);
        var wanted = edges
            .Where(edge => _rids.ContainsKey(edge.SubjectId) && _rids.ContainsKey(edge.ObjectId))
            .ToList();
        if (wanted.Count == 0)
            return;

        var existing = await EdgesLeaving(wanted.Select(edge => edge.SubjectId), wanted.Select(edge => edge.PredicateUri), ct);
        var doomed = wanted
            .SelectMany(edge => existing.GetValueOrDefault((_rids[edge.SubjectId], edge.PredicateUri, _rids[edge.ObjectId])) ?? [])
            .Distinct(StringComparer.Ordinal)
            .ToList();

        foreach (var chunk in doomed.Chunk(WriteChunkSize))
            await arcade.Script($"BEGIN; DELETE FROM [{string.Join(',', chunk)}]; COMMIT RETRY 10;", ct: ct);
    }

    /// <summary>Deletes the vertices with these IDs, and with them their edges, whether they exist or not.</summary>
    public async Task DeleteVertices(IReadOnlyCollection<string> ids, CancellationToken ct)
    {
        // In parallel or in smaller transactions it is slower. Most of the time goes to the index on
        // ClassificationId: removing one of many vertices of the same classification walks its entries.
        foreach (var chunk in ids.Chunk(WriteChunkSize))
            await arcade.Script("BEGIN; DELETE FROM Instance WHERE Id IN :ids; COMMIT RETRY 10;", new { ids = chunk }, ct);

        foreach (var id in ids)
            _rids.Remove(id);
    }

    /// <summary>
    /// Creates the vertices that do not exist and updates the others.
    /// </summary>
    /// <returns>The IDs of the vertices created, which have no edges yet.</returns>
    /// <remarks>
    /// A vertex whose metadata row is missing is taken for new and inserted without a lookup; when
    /// the unique index refuses one of them, e.g. a vertex left without its row by an interrupted
    /// flush, its transaction is rolled back and its vertices are looked up and written like the others.
    /// </remarks>
    public async Task<IReadOnlySet<string>> WriteVertices(IReadOnlyCollection<Vertex> vertices, CancellationToken ct)
    {
        var created = new HashSet<string>(StringComparer.Ordinal);
        var known = new List<Vertex>();

        foreach (var chunk in vertices.Where(vertex => vertex.New && !_rids.ContainsKey(vertex.Id)).Chunk(WriteChunkSize))
        {
            try
            {
                await Insert(chunk, created, ct);
            }
            catch (ArcadeDbException exception) when (exception.IsDuplicateKey)
            {
                known.AddRange(chunk);
            }
        }

        known.AddRange(vertices.Where(vertex => !vertex.New || _rids.ContainsKey(vertex.Id)).Where(vertex => !created.Contains(vertex.Id)));
        if (known.Count == 0)
            return created;

        await Resolve(known.Select(vertex => vertex.Id), ct);

        // A row without its vertex, e.g. after the database of the graph was set up again.
        foreach (var chunk in known.Where(vertex => !_rids.ContainsKey(vertex.Id)).Chunk(WriteChunkSize))
            await Insert(chunk, created, ct);

        foreach (var chunk in known.Where(vertex => !created.Contains(vertex.Id)).Chunk(WriteChunkSize / 2))
        {
            var script = new StringBuilder("BEGIN;\n");
            var parameters = new Dictionary<string, object>(chunk.Length * 5);
            for (var i = 0; i < chunk.Length; i++)
            {
                var vertex = chunk[i];

                // Guarded by the ID, should the RID hold another record by now.
                script.Append($"UPDATE {_rids[vertex.Id]} SET ClassificationId = :c{i}, Name = :n{i}, Status = :s{i}, Version = :v{i} WHERE Id = :i{i};\n");
                parameters[$"i{i}"] = vertex.Id;
                parameters[$"c{i}"] = vertex.ClassificationId;
                parameters[$"n{i}"] = vertex.Name;
                parameters[$"s{i}"] = vertex.Status;
                parameters[$"v{i}"] = vertex.Version;
            }

            script.Append("COMMIT RETRY 10;");
            await arcade.Script(script.ToString(), parameters, ct);
        }

        return created;
    }

    /// <summary>Inserts vertices in one transaction and keeps their RIDs.</summary>
    private async Task Insert(IReadOnlyCollection<Vertex> vertices, HashSet<string> created, CancellationToken ct)
    {
        var rows = vertices.Select(vertex => new Dictionary<string, object>
        {
            ["Id"] = vertex.Id,
            ["ClassificationId"] = vertex.ClassificationId,
            ["Name"] = vertex.Name,
            ["Status"] = vertex.Status,
            ["Version"] = vertex.Version,
        }).ToArray();

        var result = await arcade.Script(
            "BEGIN; LET $created = INSERT INTO Instance CONTENT :rows RETURN @rid, Id; COMMIT RETRY 10; RETURN $created;",
            new { rows }, ct);

        foreach (var row in result.EnumerateArray())
        {
            var id = row.GetProperty("Id").GetString()!;
            _rids[id] = Rid(row.GetProperty("@rid").GetString());
            created.Add(id);
        }
    }

    /// <summary>
    /// Creates the edges that are not there yet. An edge whose subject or object does not exist is
    /// passed over.
    /// </summary>
    /// <param name="edges">The edges, each once.</param>
    /// <param name="created">Vertices created in this flush: no edge leaves them yet, so they are not read.</param>
    /// <param name="ct">Cancels the write.</param>
    /// <returns>How many edges were passed over because an end does not exist.</returns>
    public async Task<int> WriteEdges(IReadOnlyCollection<Edge> edges, IReadOnlySet<string> created, CancellationToken ct)
    {
        if (edges.Count == 0)
            return 0;

        await EnsureEdgeTypes(edges.Select(edge => edge.PredicateUri), ct);
        await Resolve(edges.SelectMany(edge => new[] { edge.SubjectId, edge.ObjectId }), ct);

        var drawable = edges.Where(edge => _rids.ContainsKey(edge.SubjectId) && _rids.ContainsKey(edge.ObjectId)).ToList();
        var toCheck = drawable.Where(edge => !created.Contains(edge.SubjectId)).ToList();
        var existing = await EdgesLeaving(toCheck.Select(edge => edge.SubjectId), toCheck.Select(edge => edge.PredicateUri), ct);
        var missing = drawable
            .Where(edge => !existing.ContainsKey((_rids[edge.SubjectId], edge.PredicateUri, _rids[edge.ObjectId])))
            .ToList();

        foreach (var chunk in missing.Chunk(WriteChunkSize))
        {
            try
            {
                await CreateEdges(chunk, ct);
            }
            catch (ArcadeDbException)
            {
                // The database may have been set up again since the edge types were created.
                KnownEdgeTypes.Clear();
                await EnsureEdgeTypes(chunk.Select(edge => edge.PredicateUri), ct);
                await CreateEdges(chunk, ct);
            }
        }

        return edges.Count - drawable.Count;
    }

    /// <summary>Creates edges in one transaction, a <c>FOREACH</c> per predicate.</summary>
    private async Task CreateEdges(IReadOnlyCollection<Edge> edges, CancellationToken ct)
    {
        var script = new StringBuilder("BEGIN;\n");
        var parameters = new Dictionary<string, object>();
        var i = 0;
        foreach (var group in edges.GroupBy(edge => edge.PredicateUri, StringComparer.Ordinal))
        {
            parameters[$"e{i}"] = group
                .Select(edge => new Dictionary<string, string> { ["s"] = _rids[edge.SubjectId], ["o"] = _rids[edge.ObjectId] })
                .ToArray();
            script.Append($"FOREACH ($r IN :e{i}) {{ CREATE EDGE {TypeName(group.Key)} FROM $r.s TO $r.o; }}\n");
            i++;
        }

        script.Append("COMMIT RETRY 10;");
        await arcade.Script(script.ToString(), parameters, ct);
    }

    /// <summary>Looks up the RIDs not known yet of the given IDs; those that do not exist stay unknown.</summary>
    private async Task Resolve(IEnumerable<string> ids, CancellationToken ct)
    {
        var unknown = ids.Where(id => !_rids.ContainsKey(id)).Distinct(StringComparer.Ordinal).ToList();
        if (unknown.Count == 0)
            return;

        var timer = System.Diagnostics.Stopwatch.StartNew();

        using var gate = new SemaphoreSlim(ParallelLookups);
        var results = await Task.WhenAll(unknown.Chunk(LookupChunkSize).Select(async chunk =>
        {
            await gate.WaitAsync(ct);
            try
            {
                return await arcade.Sql("SELECT @rid AS rid, Id FROM Instance WHERE Id IN :ids", new { ids = chunk }, ct);
            }
            finally
            {
                gate.Release();
            }
        }));

        foreach (var row in results.SelectMany(result => result.EnumerateArray()))
            _rids[row.GetProperty("Id").GetString()!] = Rid(row.GetProperty("rid").GetString());

        LookupTime += timer.Elapsed;
    }

    /// <summary>
    /// The edges of the given predicates leaving the given instances whose RIDs are known: by
    /// subject RID, predicate and object RID, the RIDs of the edges.
    /// </summary>
    private async Task<Dictionary<(string, string, string), List<string>>> EdgesLeaving(
        IEnumerable<string> subjectIds, IEnumerable<string> predicateUris, CancellationToken ct)
    {
        var edges = new Dictionary<(string, string, string), List<string>>();
        var subjects = subjectIds.Distinct(StringComparer.Ordinal).Where(_rids.ContainsKey).Select(id => _rids[id]).ToList();
        if (subjects.Count == 0)
            return edges;

        var timer = System.Diagnostics.Stopwatch.StartNew();

        // Only the predicates asked for, so a node with many edges of other types is not read in full.
        var predicates = predicateUris.Distinct(StringComparer.Ordinal).ToList();
        var types = predicates.All(IsPlainLiteral) ? string.Join(',', predicates.Select(p => $"'{p}'")) : string.Empty;

        foreach (var chunk in subjects.Chunk(EdgeReadChunkSize))
        {
            var rows = await arcade.Sql(
                $"SELECT @rid AS e, @out AS s, @type AS p, @in AS o FROM (SELECT expand(outE({types})) FROM [{string.Join(',', chunk)}])", ct: ct);
            foreach (var row in rows.EnumerateArray())
            {
                var key = (row.GetProperty("s").GetString()!, row.GetProperty("p").GetString()!, row.GetProperty("o").GetString()!);
                if (!edges.TryGetValue(key, out var found))
                    edges[key] = found = [];
                found.Add(Rid(row.GetProperty("e").GetString()));
            }
        }

        EdgeReadTime += timer.Elapsed;
        return edges;
    }

    /// <summary>Creates the edge types of the predicates not known to exist yet.</summary>
    private async Task EnsureEdgeTypes(IEnumerable<string> predicateUris, CancellationToken ct)
    {
        foreach (var predicateUri in predicateUris.Distinct(StringComparer.Ordinal))
        {
            if (KnownEdgeTypes.ContainsKey(predicateUri))
                continue;

            await arcade.Sql($"CREATE EDGE TYPE {TypeName(predicateUri)} IF NOT EXISTS", ct: ct);
            KnownEdgeTypes[predicateUri] = true;
        }
    }

    /// <summary>A RID as ArcadeDB writes it, checked before it goes into a statement.</summary>
    private static string Rid(string? rid) =>
        rid is not null && RidPattern().IsMatch(rid) ? rid : throw new DatabaseException($"ArcadeDB returned the record id '{rid}'.");

    /// <summary>A type name in backticks; a predicate URI contains characters SQL takes for operators.</summary>
    private static string TypeName(string predicateUri) =>
        predicateUri.Contains('`') ? throw new DatabaseException($"The predicate '{predicateUri}' contains a backtick.") : $"`{predicateUri}`";

    /// <summary>Whether the text can go into a SQL string literal as it is.</summary>
    private static bool IsPlainLiteral(string text) => !text.Contains('\'') && !text.Contains('\\');

    [GeneratedRegex(@"^#\d+:\d+$")]
    private static partial Regex RidPattern();
}
