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
using Gaeco.Instance.Domain.Repositories;
using Gaeco.Instance.Infrastructure.Repositories;
using Gaeco.Instance.Infrastructure.Tests.TestUtils.Collection;
using Gaeco.Instance.Infrastructure.Tests.TestUtils.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace Gaeco.Instance.Infrastructure.Tests.Benchmarks;

/// <summary>
/// A rebuild by mark and sweep against ArcadeDB and PostgreSQL in containers, through the read path
/// of the service, with the time each step takes: reading the topic again marks what the use case
/// holds with the new generation and writes nothing else for what is unchanged; the sweep lets go of
/// what the topic no longer holds, and deletes only what no other use case holds.
/// </summary>
/// <remarks><c>GRAPH_REBUILD_NODES</c> sets the size, 3,000 nodes by default, with two relations each.</remarks>
[Collection(nameof(DatabaseTestCollection))]
[Trait("Category", "Integration")]
public class GraphRebuildBenchmark(
    ArcadeDbDatabaseFixture graph, PostgresDatabaseFixture database, ITestOutputHelper output) : IClassFixture<PostgresDatabaseFixture>
{
    private static readonly Guid UseCase = Guid.Parse("2a7c0000-0000-0000-0000-00000000000a");
    private static readonly Guid OtherUseCase = Guid.Parse("2a7c0000-0000-0000-0000-00000000000b");
    private const string Classification = "https://ibpdi.datacat.org/class/Building";
    private const string Predicate = "https://gaeco.ekkodale.com/ontology/containsElement";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ARebuild_MarksWhatItReadsAgain_AndSweepsOnlyWhatTheTopicNoLongerHolds()
    {
        var nodeCount = int.TryParse(Environment.GetEnvironmentVariable("GRAPH_REBUILD_NODES"), out var size) ? size : 3_000;
        var g = graph.TraversalSource;
        await using (var context = database.CreateContext())
        {
            await context.InstanceMetadata.ExecuteDeleteAsync(Ct);
            await context.PendingRelations.ExecuteDeleteAsync(Ct);
            await context.InstanceMemberships.ExecuteDeleteAsync(Ct);
            await context.RelationMemberships.ExecuteDeleteAsync(Ct);
        }

        var ids = Enumerable.Range(0, nodeCount).Select(i => $"node-{i:D6}").ToArray();
        var relations = ids.SelectMany((id, i) => new[] { (id, ids[(i + 1) % nodeCount]), (id, ids[(i + 7) % nodeCount]) }).ToList();
        // The rebuilt topic no longer holds the first 200 nodes; the other use case holds the first 100.
        var gone = ids.Take(200).ToHashSet(StringComparer.Ordinal);
        var kept = relations.Where(r => !gone.Contains(r.Item1) && !gone.Contains(r.Item2)).ToList();

        var first = await ReadAsync(g, Topic(UseCase, ids, relations), new UseCaseReading(1, false));
        await ReadAsync(g, Topic(OtherUseCase, ids.Take(100).ToArray(), []), new UseCaseReading(1, false));

        var rebuild = await ReadAsync(g, Topic(UseCase, ids.Skip(200).ToArray(), kept), new UseCaseReading(2, true));
        rebuild.Vertices.ShouldBe(0);
        rebuild.Edges.ShouldBe(0);
        rebuild.Notifications.ShouldBe(0);

        var sweep = Stopwatch.StartNew();
        var removed = await Removal(g).TakeOutAsync(UseCase, below: 2, Ct);
        sweep.Stop();

        removed.Instances.ShouldBe(200);
        removed.Deleted.ShouldBe(100);
        (await g.V().HasLabel("Instance").Count().Promise(t => t.Next(), Ct)).ShouldBe(nodeCount - 100);
        (await g.E().Count().Promise(t => t.Next(), Ct)).ShouldBe(kept.Count);
        await using (var context = database.CreateContext())
        {
            (await context.InstanceMemberships.Where(m => m.UseCaseId == UseCase).Select(m => m.Generation).Distinct().ToListAsync(Ct)).ShouldBe([2L]);
            (await context.InstanceMemberships.CountAsync(m => m.UseCaseId == UseCase, Ct)).ShouldBe(nodeCount - 200);
            (await context.InstanceMemberships.CountAsync(m => m.UseCaseId == OtherUseCase, Ct)).ShouldBe(100);
            (await context.RelationMemberships.Where(m => m.UseCaseId == UseCase).Select(m => m.Generation).Distinct().ToListAsync(Ct)).ShouldBe([2L]);
            (await context.RelationMemberships.CountAsync(Ct)).ShouldBe(kept.Count);
        }

        output.WriteLine(
            $"{nodeCount:N0} nodes, {relations.Count:N0} relations: first read {first.Time.TotalSeconds:N1} s; " +
            $"rebuild read {rebuild.Time.TotalSeconds:N1} s ({rebuild.Postgres.TotalSeconds:N1} s PostgreSQL, nothing written to ArcadeDB); " +
            $"sweep of 200 nodes and {relations.Count - kept.Count} relations {sweep.Elapsed.TotalSeconds:N1} s");
    }

    private UseCaseGraphRemoval Removal(GraphTraversalSource g)
    {
        var services = new ServiceCollection();
        services.AddScoped(_ => database.CreateContext());
        services.AddScoped<IInstanceRepository>(sp => new GremlinInstanceRepository(g, sp.GetRequiredService<InstanceServiceDbContext>(), ArcadeDbDatabaseFixture.Http));
        services.AddScoped<IGraphEventStore>(sp => new GraphEventStore(sp.GetRequiredService<InstanceServiceDbContext>()));
        return new UseCaseGraphRemoval(services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
            Substitute.For<IGraphChangeNotifier>(), NullLogger<UseCaseGraphRemoval>.Instance);
    }

    private sealed record Read(TimeSpan Time, TimeSpan Postgres, int Vertices, int Edges, int Notifications);

    /// <summary>Reads the messages in batches as the reader takes them, one scope per batch.</summary>
    private async Task<Read> ReadAsync(GraphTraversalSource g, IReadOnlyList<ConsumedMessage> messages, UseCaseReading reading)
    {
        var notifier = new GraphChangeNotifier();
        var readings = messages.Select(m => GraphTopics.TryParseCurrent(m.Topic, out var useCase) ? useCase : Guid.Empty).Distinct().ToDictionary(useCase => useCase, _ => reading);
        var total = Stopwatch.StartNew();
        TimeSpan postgres = default;
        int vertices = 0, edges = 0, notifications = 0;
        foreach (var batch in messages.Chunk(GraphChangesConsumer.BatchSize))
        {
            await using var context = database.CreateContext();
            var repository = new GremlinInstanceRepository(g, context, ArcadeDbDatabaseFixture.Http);
            var applier = new GraphEventApplier(
                NullLogger<GraphEventApplier>.Instance, repository, new GraphEventStore(context), notifier, Substitute.For<IBatchAppliedNotifier>());
            var handler = new GraphChangesHandler(NullLogger<GraphChangesHandler>.Instance, applier, new DeletedUseCaseStore(context));

            var result = await handler.Handle(batch, readings, Ct);
            result.Failure.ShouldBeNull();

            postgres += repository.FlushTimings.Postgres;
            vertices += repository.FlushTimings.VertexCount;
            edges += repository.FlushTimings.EdgeCount;
            while (notifier.Reader.TryRead(out _))
                notifications++;
        }
        return new Read(total.Elapsed, postgres, vertices, edges, notifications);
    }

    /// <summary>The state topic of a use case: the nodes, then the relations.</summary>
    private static List<ConsumedMessage> Topic(Guid useCase, string[] ids, IReadOnlyList<(string Subject, string Object)> relations)
    {
        var topic = GraphTopics.Current(useCase);
        var messages = new List<ConsumedMessage>(ids.Length + relations.Count);
        foreach (var id in ids)
        {
            var state = new NodeState
            {
                NodeId = id, Classification = Classification, Version = 1, Status = NodeStatus.Active,
                Values = new Dictionary<string, string?> { ["https://ibpdi.org/ontology/2.0/Building/Name"] = id }, CausedBy = "upload-1",
            };
            messages.Add(Message(topic, messages.Count, GraphEventTypes.NodeUpserted, GraphKeys.Node(id), state));
        }
        foreach (var (subject, target) in relations)
        {
            var state = new RelationState { Subject = subject, Predicate = Predicate, Object = target, Version = 1, CausedBy = "upload-1" };
            messages.Add(Message(topic, messages.Count, GraphEventTypes.RelationUpserted, GraphKeys.Relation(state), state));
        }
        return messages;
    }

    private static ConsumedMessage Message(string topic, long offset, string eventType, string key, StateEvent state) =>
        new(topic, 0, offset, GraphJson.SerializeToUtf8Bytes(state), GraphHeaders.Create(eventType, "core-event-router").ToDictionary(), key);
}
