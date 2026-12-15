// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Diagnostics;
using Gaeco.Graph.Contracts;
using Gremlin.Net.Process.Traversal;
using Gaeco.Instance.Api.Messaging;
using Gaeco.Instance.Api.Messaging.Consumers;
using Gaeco.Instance.Api.Services;
using Gaeco.Instance.Api.Utilities;
using Gaeco.Instance.Api.Utilities.Interfaces;
using Gaeco.Instance.Infrastructure.Repositories;
using Gaeco.Instance.Infrastructure.Tests.TestUtils.Collection;
using Gaeco.Instance.Infrastructure.Tests.TestUtils.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace Gaeco.Instance.Infrastructure.Tests.Benchmarks;

/// <summary>
/// Reads a state topic of the size of the IFC use case through the read path of the service:
/// <see cref="GraphChangesHandler"/> in batches as the consumer takes them, one scope per batch,
/// against ArcadeDB and PostgreSQL in containers. Then deletes it all with tombstones, as the router
/// does for a deleted use case. Explicit: it takes minutes.
/// </summary>
/// <remarks>
/// The shape follows the IFC topic: about three relations per node, from containers with up to
/// 200 relations each, the nodes spread over <c>GRAPH_BENCH_CLASSES</c> classifications (50 by
/// default; deleting a vertex costs more the more vertices share its classification, through the
/// index on <c>ClassificationId</c>). Every hundredth node is archived, so the relations at it are parked and the
/// search for parked relations runs as it does live. The tombstones come in the router's order for
/// a deleted use case: every node, then every relation. <c>GRAPH_BENCH_NODES</c>, <c>GRAPH_BENCH_RELATIONS</c> and
/// <c>GRAPH_BENCH_BATCH</c> set other sizes.
/// </remarks>
[Collection(nameof(DatabaseTestCollection))]
[Trait("Category", "Benchmark")]
public class GraphStateReadBenchmark(
    ArcadeDbDatabaseFixture graph, PostgresDatabaseFixture database, ITestOutputHelper output) : IClassFixture<PostgresDatabaseFixture>
{
    private static readonly Guid UseCase = Guid.Parse("1f6b228a-b730-4c95-98d9-d12681a1ac39");
    private const string Classification = "https://ibpdi.datacat.org/class/Building";
    private const string NameProperty = "https://ibpdi.org/ontology/2.0/Building/Name";

    private static readonly string[] Predicates =
    [
        "https://gaeco.ekkodale.com/ontology/containsElement",
        "https://gaeco.ekkodale.com/ontology/aggregates",
        "https://ibpdi.org/ontology/2.0/addressHasBuilding",
    ];

    /// <summary>As many messages per batch as <see cref="GraphChangesConsumer"/> takes at most.</summary>
    private static readonly int BatchSize = SizeOf("GRAPH_BENCH_BATCH", GraphChangesConsumer.BatchSize);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    public async Task Measure_ReadingAndDeletingTheStateOfAnIfcSizedUseCase()
    {
        var nodeCount = SizeOf("GRAPH_BENCH_NODES", 50_000);
        var classes = SizeOf("GRAPH_BENCH_CLASSES", 50);
        var relationCount = SizeOf("GRAPH_BENCH_RELATIONS", 150_000);

        // GRAPH_BENCH_USE_CASES=3: the router publishes the same state on the topics of three use
        // cases that may read it, one after the other.
        var useCases = SizeOf("GRAPH_BENCH_USE_CASES", 1);
        var g = graph.TraversalSource;
        await using (var context = database.CreateContext())
        {
            await context.InstanceMetadata.ExecuteDeleteAsync(Ct);
            await context.PendingRelations.ExecuteDeleteAsync(Ct);
            await context.InstanceMemberships.ExecuteDeleteAsync(Ct);
            await context.RelationMemberships.ExecuteDeleteAsync(Ct);
        }

        var (messages, parked) = Topic(nodeCount, relationCount, classes);
        output.WriteLine($"{nodeCount:N0} nodes in {classes} classifications, {relationCount:N0} relations ({parked:N0} parked), {messages.Count:N0} messages, batches of {BatchSize:N0}, {useCases} use case(s)");

        var first = await ReadAsync(g, messages, "first read");
        await ShouldHoldAsync(g, nodeCount, relationCount - parked, parked, holders: 1);

        var again = await ReadAsync(g, messages, "read again");
        await ShouldHoldAsync(g, nodeCount, relationCount - parked, parked, holders: 1);

        var others = Enumerable.Range(1, useCases - 1).Select(i => OnTopicOf(messages, OtherUseCase(i))).ToList();
        for (var i = 0; i < others.Count; i++)
        {
            var read = await ReadAsync(g, others[i], $"use case {i + 2}");
            await ShouldHoldAsync(g, nodeCount, relationCount - parked, parked, holders: i + 2);
            output.WriteLine($"use case {i + 2}: {messages.Count / read.TotalSeconds:N0} messages/s");
        }

        // The use case deleted by the router: a tombstone for every node, then for every relation;
        // GRAPH_BENCH_RELATIONS_FIRST=1 sends the relations first. While other use cases hold the
        // nodes and relations, they stay.
        var relationsFirst = Environment.GetEnvironmentVariable("GRAPH_BENCH_RELATIONS_FIRST") == "1";
        var nodeTombstones = messages.Where(message => message.Key!.StartsWith(GraphKeys.NodeKind, StringComparison.Ordinal));
        var relationTombstones = messages.Where(message => message.Key!.StartsWith(GraphKeys.RelationKind, StringComparison.Ordinal));
        var tombstones = (relationsFirst ? relationTombstones.Concat(nodeTombstones) : nodeTombstones.Concat(relationTombstones))
            .Select((message, offset) => message with { Offset = offset, Value = null, Headers = new Dictionary<string, string>() })
            .ToList();
        foreach (var (other, i) in others.Select((other, i) => (other, i)))
        {
            await ReadAsync(g, OnTopicOf(tombstones, OtherUseCase(i + 1)), $"tombstones of use case {i + 2}");
            await ShouldHoldAsync(g, nodeCount, relationCount - parked, parked, holders: others.Count - i);
        }

        var deleted = await ReadAsync(g, tombstones, "tombstones");
        await ShouldHoldAsync(g, 0, 0, 0, holders: 0);

        var deletedAgain = await ReadAsync(g, tombstones, "tombstones of a use case deleted already");
        await ShouldHoldAsync(g, 0, 0, 0, holders: 0);

        output.WriteLine(
            $"first read: {messages.Count / first.TotalSeconds:N0} messages/s; read again: {messages.Count / again.TotalSeconds:N0} messages/s; " +
            $"tombstones: {tombstones.Count / deleted.TotalSeconds:N0} messages/s; tombstones again: {tombstones.Count / deletedAgain.TotalSeconds:N0} messages/s");
    }

    /// <summary>The ID of another use case reading the same state.</summary>
    private static Guid OtherUseCase(int index) => Guid.Parse($"1f6b228a-b730-4c95-98d9-{index:D12}");

    /// <summary>The messages as the topic of another use case carries them.</summary>
    private static List<ConsumedMessage> OnTopicOf(IEnumerable<ConsumedMessage> messages, Guid useCase) =>
        messages.Select(message => message with { Topic = GraphTopics.Current(useCase) }).ToList();

    private async Task ShouldHoldAsync(GraphTraversalSource g, int nodes, int relations, int parked, int holders)
    {
        (await g.V().HasLabel("Instance").Count().Promise(t => t.Next(), Ct)).ShouldBe(nodes);
        (await g.E().Count().Promise(t => t.Next(), Ct)).ShouldBe(relations);
        await using var context = database.CreateContext();
        (await context.InstanceMetadata.CountAsync(Ct)).ShouldBe(nodes);
        (await context.PendingRelations.CountAsync(Ct)).ShouldBe(parked);
        (await context.InstanceMemberships.CountAsync(Ct)).ShouldBe(nodes * holders);
    }

    private async Task<TimeSpan> ReadAsync(GraphTraversalSource g, IReadOnlyList<ConsumedMessage> messages, string label)
    {
        var notifier = new GraphChangeNotifier();
        var batches = Substitute.For<IBatchAppliedNotifier>();
        var logger = new OutputLogger<GraphChangesHandler>(output, every: Math.Max(1, messages.Count / BatchSize / 8));
        var total = Stopwatch.StartNew();
        TimeSpan postgres = default, deletions = default, vertices = default, edges = default;
        var notifications = 0;

        foreach (var batch in messages.Chunk(BatchSize))
        {
            await using var context = database.CreateContext();
            var repository = new GremlinInstanceRepository(g, context, ArcadeDbDatabaseFixture.Http);
            var applier = new GraphEventApplier(
                NullLogger<GraphEventApplier>.Instance, repository, new GraphEventStore(context), notifier, batches);
            var handler = new GraphChangesHandler(logger, applier, new DeletedUseCaseStore(context));

            var result = await handler.Handle(batch, new Dictionary<Guid, UseCaseReading>(), Ct);
            result.Failure.ShouldBeNull();
            result.Handled.ShouldBe(batch.Length);

            postgres += repository.FlushTimings.Postgres;
            deletions += repository.FlushTimings.Deletions;
            vertices += repository.FlushTimings.Vertices;
            edges += repository.FlushTimings.Edges;

            // The broadcast worker drains the queue in the service.
            while (notifier.Reader.TryRead(out _))
                notifications++;
        }

        total.Stop();
        var other = total.Elapsed - postgres - deletions - vertices - edges;
        output.WriteLine(
            $"{label}: {total.Elapsed.TotalSeconds:N1} s ({messages.Count / total.Elapsed.TotalSeconds:N0} messages/s); " +
            $"PostgreSQL {postgres.TotalSeconds:N1} s, ArcadeDB deletions {deletions.TotalSeconds:N1} s, " +
            $"vertices {vertices.TotalSeconds:N1} s, edges {edges.TotalSeconds:N1} s, everything else {other.TotalSeconds:N1} s; " +
            $"{notifications:N0} notifications");
        return total.Elapsed;
    }

    /// <summary>
    /// The messages of the state topic: every node, then every relation, as the router writes a run;
    /// and how many relations touch an archived node.
    /// </summary>
    private static (List<ConsumedMessage> Messages, int Parked) Topic(int nodeCount, int relationCount, int classes)
    {
        var random = new Random(7);
        var ids = Enumerable.Range(0, nodeCount).Select(_ => Guid.NewGuid().ToString()).ToArray();
        var containers = Math.Max(1, relationCount / 200);
        var topic = GraphTopics.Current(UseCase);
        var messages = new List<ConsumedMessage>(nodeCount + relationCount);
        var offset = 0L;

        var archived = new HashSet<string>(ids.Where((_, i) => i % 100 == 99), StringComparer.Ordinal);
        foreach (var id in ids)
        {
            var values = new Dictionary<string, string?> { [NameProperty] = $"Element {offset}" };
            for (var p = 0; p < 8; p++)
                values[$"https://gaeco.ekkodale.com/ontology/property{p}"] = $"value {random.Next(1000)}";

            var state = new NodeState
            {
                NodeId = id, Classification = $"{Classification}{offset % classes}", Version = 1,
                Status = archived.Contains(id) ? NodeStatus.Archived : NodeStatus.Active,
                Archived = archived.Contains(id) ? new ArchiveInfo { By = "excel", At = DateTimeOffset.UtcNow, Cause = "Withdrawn" } : null,
                Values = values, CausedBy = "upload-1",
            };
            messages.Add(Message(topic, offset++, GraphEventTypes.NodeUpserted, GraphKeys.Node(id), state));
        }

        // The relations of a subject together, as the router writes them.
        var seen = new HashSet<(string, string, string)>();
        var parked = 0;
        for (var i = 0; seen.Count < relationCount; i++)
        {
            var relation = (ids[i * containers / relationCount % containers], Predicates[random.Next(Predicates.Length)], ids[containers + random.Next(nodeCount - containers)]);
            if (!seen.Add(relation))
                continue;
            if (archived.Contains(relation.Item1) || archived.Contains(relation.Item3))
                parked++;

            var state = new RelationState
            {
                Subject = relation.Item1, Predicate = relation.Item2, Object = relation.Item3, Version = 1, CausedBy = "upload-1",
            };
            messages.Add(Message(topic, offset++, GraphEventTypes.RelationUpserted, GraphKeys.Relation(state), state));
        }

        return (messages, parked);
    }

    private static ConsumedMessage Message(string topic, long offset, string eventType, string key, StateEvent state) =>
        new(topic, 0, offset, GraphJson.SerializeToUtf8Bytes(state), GraphHeaders.Create(eventType, "core-event-router").ToDictionary(), key);

    private static int SizeOf(string variable, int fallback) =>
        int.TryParse(Environment.GetEnvironmentVariable(variable), out var size) ? size : fallback;

    /// <summary>Writes every <c>every</c>-th Information entry, and every warning, to the test output.</summary>
    private sealed class OutputLogger<T>(ITestOutputHelper output, int every) : ILogger<T>
    {
        private int _count;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel > LogLevel.Information || _count++ % every == 0)
                output.WriteLine(exception is null ? formatter(state, exception) : $"{formatter(state, exception)} {exception.GetType().Name}: {exception.Message}");
        }
    }
}
