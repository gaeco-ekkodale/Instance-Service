// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Confluent.Kafka;
using Gaeco.Graph.Contracts;
using Gaeco.UseCase.Projection;
using Gaeco.Instance.Api.Messaging;
using Gaeco.Instance.Api.Messaging.Consumers;
using Gaeco.Instance.Api.Options;
using Gaeco.Instance.Api.Services;
using Gaeco.Instance.Api.Tests.TestData;
using Gaeco.Instance.Api.Utilities.Interfaces;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Graph;
using Gaeco.Instance.Domain.Models.Messaging;
using Gaeco.Instance.Domain.Repositories;
using Gaeco.Instance.Infrastructure;
using Gaeco.Instance.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;
using System.Text;

namespace Gaeco.Instance.Api.Tests.Messaging;

/// <summary>
/// The state topic reader against a real broker and database, with the graph as a record of what each
/// use case holds in which generation: positions kept with the topic id and moved only from where the
/// reader saw them, rebuilds by mark and sweep that resume after an interruption, the empty-topic guard,
/// topics deleted or recreated under the reader, and the use cases the use case projection reports.
/// </summary>
[Collection(nameof(BrokerCollection))]
public sealed class StateTopicReaderTests(BrokerFixture broker)
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(60);

    /// <summary>A timestamp older than the state topics' <c>delete.retention.ms</c> of 7 days.</summary>
    private static readonly DateTimeOffset BeyondRetention = DateTimeOffset.UtcNow.AddDays(-8);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// The graph as far as the reader concerns it: the nodes each use case holds, with their
    /// generations, and what happened, in order. Applies node states and tombstones; sweeps like the
    /// repository.
    /// </summary>
    private sealed class FakeGraph : IGraphEventApplier
    {
        private readonly Lock _lock = new();
        private readonly Dictionary<(Guid UseCase, string Id), long> _members = [];
        private readonly List<string> _events = [];

        /// <summary>Runs before each batch is applied, on the reader's thread.</summary>
        public Func<Task>? BeforeBatch { get; set; }

        /// <summary>Runs before each sweep step, on the reader's thread.</summary>
        public Action? BeforeSweep { get; set; }

        public FlushTimings FlushTimings { get; } = new();

        public PrepareTimings PrepareTimings { get; } = new();

        public void Hold(Guid useCase, string id, long generation)
        {
            lock (_lock)
                _members[(useCase, id)] = generation;
        }

        public Dictionary<string, long> HeldBy(Guid useCase)
        {
            lock (_lock)
                return _members.Where(m => m.Key.UseCase == useCase).ToDictionary(m => m.Key.Id, m => m.Value);
        }

        public List<string> Events
        {
            get
            {
                lock (_lock)
                    return [.. _events];
            }
        }

        public async Task Prepare(IReadOnlyCollection<GraphStateMessage> messages, CancellationToken cancellationToken = default)
        {
            if (BeforeBatch is { } before)
                await before();
        }

        public Task<GraphEventOutcome> Apply(GraphStateMessage message, CancellationToken cancellationToken = default)
        {
            lock (_lock)
            {
                var id = message.Key.Parts[0];
                if (message.State is null)
                    _members.Remove((message.UseCase, id));
                else
                    _members[(message.UseCase, id)] = message.Generation;
                _events.Add($"apply {id} {message.Generation}");
            }
            return Task.FromResult(GraphEventOutcome.Applied());
        }

        public Task Flush(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public void Discard()
        {
        }

        /// <summary>Takes up to <paramref name="count"/> nodes out of the use case, those below a generation if given.</summary>
        public UseCaseRemoval Sweep(Guid useCase, long? below, int count)
        {
            BeforeSweep?.Invoke();
            lock (_lock)
            {
                var gone = _members.Where(m => m.Key.UseCase == useCase && (below is null || m.Value < below))
                    .Select(m => m.Key.Id).Order(StringComparer.Ordinal).Take(count).ToList();
                foreach (var id in gone)
                {
                    _members.Remove((useCase, id));
                    _events.Add($"sweep {id}");
                }
                return new UseCaseRemoval(gone, gone);
            }
        }
    }

    /// <summary>One use case's topic, the reader's options and the graph it reads into.</summary>
    /// <summary>
    /// The use cases assigned to the service: every use case unless a test answers otherwise.
    /// <see cref="Answer(Guid[])"/> is a new answer of the broker, as a request of the API would bring.
    /// </summary>
    private sealed class FakeAssignedUseCases : IAssignedUseCases
    {
        private static readonly IReadOnlySet<Guid> Every = EveryUseCase();
        private long _version;
        private IReadOnlySet<Guid> _assigned = Every;

        public long Version => Interlocked.Read(ref _version);

        public Task<IReadOnlySet<Guid>> GetAsync(CancellationToken ct = default) => Task.FromResult(Volatile.Read(ref _assigned));

        /// <summary>A new answer: the use cases <paramref name="assigned"/>.</summary>
        public void Answer(params Guid[] assigned) => Answer(assigned.ToHashSet());

        /// <summary>A new answer: every use case.</summary>
        public void AnswerEvery() => Answer(Every);

        private void Answer(IReadOnlySet<Guid> assigned)
        {
            Volatile.Write(ref _assigned, assigned);
            Interlocked.Increment(ref _version);
        }

        private static IReadOnlySet<Guid> EveryUseCase()
        {
            var every = Substitute.For<IReadOnlySet<Guid>>();
            every.Contains(Arg.Any<Guid>()).Returns(true);
            return every;
        }
    }

    private sealed class World : IAsyncDisposable
    {
        /// <param name="broker">The test broker.</param>
        /// <param name="connectionString">A database of the world's own: the reader reads every use case with a stored position.</param>
        public World(BrokerFixture broker, string connectionString)
        {
            UseCase = Guid.NewGuid();
            Topic = GraphTopics.Current(UseCase);
            Options = broker.Options();
            ConnectionString = connectionString;

            var instances = Substitute.For<IInstanceRepository>();
            instances.HoldsAny(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(call => Graph.HeldBy(call.Arg<Guid>()).Count > 0);
            instances.HighestGeneration(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(call => Graph.HeldBy(call.Arg<Guid>()).Values.DefaultIfEmpty(0).Max());
            instances.DeleteInstancesOfUseCase(Arg.Any<Guid>(), Arg.Any<long?>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns(call => Graph.Sweep(call.ArgAt<Guid>(0), call.ArgAt<long?>(1), call.ArgAt<int>(2)));
            instances.DeleteRelationsOfUseCase(Arg.Any<Guid>(), Arg.Any<long?>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns(new RelationRemoval(0, []));

            var services = new ServiceCollection();
            services.AddLogging();
            services.AddDbContext<InstanceServiceDbContext>(o => o.UseNpgsql(connectionString));
            services.AddScoped<IConsumerCheckpointStore, ConsumerCheckpointStore>();
            services.AddScoped<IDeletedUseCaseStore, DeletedUseCaseStore>();
            services.AddScoped<GraphChangesHandler>();
            services.AddSingleton<IGraphEventApplier>(Graph);
            services.AddSingleton(instances);
            services.AddSingleton(Substitute.For<IGraphEventStore>());
            services.AddSingleton(Positions);
            var catalog = Substitute.For<IUseCaseCatalog>();
            catalog.GetUseCasesAsync(Arg.Any<CancellationToken>())
                .Returns(_ => Projected ? [new UseCaseInfo(UseCase, "use case", null)] : (IReadOnlyList<UseCaseInfo>)[]);
            services.AddSingleton(catalog);
            Services = services.BuildServiceProvider();
        }

        /// <summary>Whether the use case projection holds the use case when the reader starts.</summary>
        public bool Projected { get; set; } = true;

        /// <summary>What the use case projection's hook reports.</summary>
        public StateTopicUseCases UseCases { get; } = new();

        /// <summary>The use cases assigned to the service.</summary>
        public FakeAssignedUseCases Assigned { get; } = new();

        /// <summary>The places on the boards.</summary>
        public INodePositionStore Positions { get; } = Substitute.For<INodePositionStore>();

        public Guid UseCase { get; }

        public string Topic { get; }

        public KafkaOptions Options { get; }

        public string ConnectionString { get; }

        /// <summary>A new context on the world's database.</summary>
        public InstanceServiceDbContext Database() =>
            new(new DbContextOptionsBuilder<InstanceServiceDbContext>().UseNpgsql(ConnectionString).Options);

        public FakeGraph Graph { get; } = new();

        public GraphChangesProgress Progress { get; } = new();

        /// <summary>What the reader tells the clients.</summary>
        public IGraphChangeNotifier Notifier { get; } = Substitute.For<IGraphChangeNotifier>();

        /// <summary>What the removal tells the clients after each step.</summary>
        public IGraphChangeNotifier RemovalNotifier { get; } = Substitute.For<IGraphChangeNotifier>();

        public ServiceProvider Services { get; }

        public Action<ConsumerConfig>? Configure { get; set; }

        public UseCaseReadProgress? ProgressOfUseCase => Progress.Current.UseCases.GetValueOrDefault(UseCase);

        public GraphChangesConsumer Reader()
        {
            var scopes = Services.GetRequiredService<IServiceScopeFactory>();
            var removal = new UseCaseGraphRemoval(scopes, RemovalNotifier, NullLogger<UseCaseGraphRemoval>.Instance);
            return new(scopes, Microsoft.Extensions.Options.Options.Create(Options), Progress, UseCases, Assigned,
                new UseCaseCleanup(scopes, removal, NullLogger<UseCaseCleanup>.Instance), removal,
                new RebuildChanges(), Notifier, NullLogger<GraphChangesConsumer>.Instance)
            {
                Configure = Configure,
            };
        }

        public async Task<ConsumerCheckpoint?> CheckpointAsync()
        {
            await using var scope = Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<IConsumerCheckpointStore>().Load(Topic);
        }

        public ValueTask DisposeAsync() => Services.DisposeAsync();
    }

    /// <summary>Writes node states, and tombstones for ids starting with "-", in one transaction, as the router does.</summary>
    private void Send(string topic, bool abort, params string[] ids) => SendRaw(topic, abort, Nodes(ids));

    /// <summary>
    /// Writes node states and tombstones like <see cref="Send"/> with the timestamp <paramref name="time"/>,
    /// outside a transaction: a commit marker would carry the time it is written.
    /// </summary>
    private void SendWrittenAt(string topic, DateTimeOffset time, params string[] ids)
    {
        using var producer = new ProducerBuilder<string, string?>(new ProducerConfig { BootstrapServers = broker.Address }).Build();
        Produce(producer, topic, time, Nodes(ids));
        producer.Flush(TimeSpan.FromSeconds(30));
    }

    private static (string Key, string? Value)[] Nodes(string[] ids) => ids.Select(id => id.StartsWith('-')
        ? (GraphKeys.Node(id[1..]), (string?)null)
        : (GraphKeys.Node(id), GraphJson.Serialize(new NodeState { NodeId = id, Classification = "c", Status = NodeStatus.Active, Version = 1, CausedBy = "batch-1" })))
        .ToArray();

    /// <summary>Writes the keys and values in one transaction, a null value as a tombstone.</summary>
    private void SendRaw(string topic, bool abort, params (string Key, string? Value)[] messages)
    {
        using var producer = new ProducerBuilder<string, string?>(new ProducerConfig
        {
            BootstrapServers = broker.Address,
            TransactionalId = $"test-{Guid.NewGuid():N}",
        }).Build();
        producer.InitTransactions(TimeSpan.FromSeconds(30));
        producer.BeginTransaction();
        Produce(producer, topic, DateTimeOffset.UtcNow, messages);
        if (abort)
        {
            producer.Flush(TimeSpan.FromSeconds(30));
            producer.AbortTransaction(TimeSpan.FromSeconds(30));
        }
        else
            producer.CommitTransaction(TimeSpan.FromSeconds(30));
    }

    private static void Produce(IProducer<string, string?> producer, string topic, DateTimeOffset time, (string Key, string? Value)[] messages)
    {
        foreach (var (key, value) in messages)
        {
            var tombstone = value is null;
            var headers = new Headers();
            foreach (var (name, header) in GraphHeaders.Create(tombstone ? GraphEventTypes.NodeDeleted : GraphEventTypes.NodeUpserted, "core-event-router", tombstone: tombstone))
                headers.Add(name, Encoding.UTF8.GetBytes(header));
            producer.Produce(topic, new Message<string, string?> { Key = key, Value = value, Headers = headers, Timestamp = new Timestamp(time) });
        }
    }

    /// <summary>Runs a reader until <paramref name="done"/> holds, then stops it.</summary>
    private static async Task ReadUntilAsync(World world, Func<bool> done, string what)
    {
        var reader = world.Reader();
        await reader.StartAsync(Ct);
        try
        {
            await WaitUntilAsync(done, what);
        }
        finally
        {
            await reader.StopAsync(CancellationToken.None);
        }
    }

    private static async Task WaitUntilAsync(Func<bool> done, string what)
    {
        var deadline = DateTime.UtcNow + Wait;
        while (!done())
        {
            DateTime.UtcNow.ShouldBeLessThan(deadline, what);
            await Task.Delay(100, Ct);
        }
    }

    private static bool CaughtUp(World world) => world.ProgressOfUseCase is { CaughtUp: true };

    [Fact]
    public async Task ARebuild_KeepsTheUseCaseWhileItReads_AndLetsGoOfWhatTheTopicNoLongerHolds_OnlyAtItsEnd()
    {
        broker.SkipWithoutDocker();
        await using var world = new World(broker, await broker.CreateDatabaseAsync());
        await broker.CreateTopicAsync(world.Topic);
        // Held from an earlier read; there is no position, so the topic is rebuilt.
        world.Graph.Hold(world.UseCase, "old", 0);
        world.Graph.Hold(world.UseCase, "n1", 0);
        Send(world.Topic, abort: false, "n1", "n2");
        Send(world.Topic, abort: true, "aborted");
        Send(world.Topic, abort: false, "n3", "-n2");

        // What is stored when the sweep begins.
        ConsumerCheckpoint? atSweep = null;
        world.Graph.BeforeSweep = () => atSweep ??= world.CheckpointAsync().GetAwaiter().GetResult();
        await ReadUntilAsync(world, () => CaughtUp(world), "the rebuild ends");

        // Everything the topic holds was read before anything was let go; the aborted transaction never was.
        world.Graph.Events.ShouldBe(["apply n1 1", "apply n2 1", "apply n3 1", "apply n2 1", "sweep old"]);
        world.Graph.HeldBy(world.UseCase).ShouldBe(new Dictionary<string, long> { ["n1"] = 1, ["n3"] = 1 }, ignoreOrder: true);
        // Offsets: n1, n2, commit, aborted, abort, n3, -n2, commit. The end is stored only after the sweep.
        atSweep.ShouldNotBeNull();
        (atSweep.Rebuilding, atSweep.Generation, atSweep.NextOffset).ShouldBe((true, 1L, 7L));
        var checkpoint = (await world.CheckpointAsync())!;
        (checkpoint.Rebuilding, checkpoint.Generation, checkpoint.NextOffset, checkpoint.TopicId, checkpoint.ConsumerGroup)
            .ShouldBe((false, 1L, 8L, await broker.TopicIdAsync(world.Topic), world.Options.ConsumerGroup("graph-current")));
        world.ProgressOfUseCase.ShouldBe(new UseCaseReadProgress(8, 0, false, true));
        // The clients are told once, at the end, and not after each step of the sweep.
        world.Notifier.Received(1).NotifyChanged(world.UseCase);
        world.RemovalNotifier.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task TheReader_ResumesAtItsPosition_AndRebuildsARecreatedTopicUnderAHigherGeneration()
    {
        broker.SkipWithoutDocker();
        await using var world = new World(broker, await broker.CreateDatabaseAsync());
        await broker.CreateTopicAsync(world.Topic);
        Send(world.Topic, abort: false, "n1", "n2");
        await ReadUntilAsync(world, () => CaughtUp(world), "the first read");

        // The same topic: resumed after what was read, in the same generation.
        Send(world.Topic, abort: false, "n3");
        await ReadUntilAsync(world, () => CaughtUp(world) && world.Graph.HeldBy(world.UseCase).ContainsKey("n3"), "the resumed read");
        world.Graph.Events.Count(e => e.StartsWith("apply", StringComparison.Ordinal)).ShouldBe(3);
        world.Graph.HeldBy(world.UseCase).Values.ShouldAllBe(generation => generation == 1);

        // Recreated: the stored position lies within the new partition, but the topic id differs.
        await broker.RecreateTopicAsync(world.Topic);
        Send(world.Topic, abort: false, "n1", "n4", "n5", "n6", "n7", "n8");
        await ReadUntilAsync(world, () => CaughtUp(world) && world.CheckpointAsync().Result?.Generation == 2, "the rebuild");
        world.Graph.HeldBy(world.UseCase).ShouldBe(
            new Dictionary<string, long> { ["n1"] = 2, ["n4"] = 2, ["n5"] = 2, ["n6"] = 2, ["n7"] = 2, ["n8"] = 2 }, ignoreOrder: true);
        (await world.CheckpointAsync())!.TopicId.ShouldBe(await broker.TopicIdAsync(world.Topic));
    }

    [Fact]
    public async Task TheReader_CaughtUp_CommitsTheTopicEnd_ToItsConsumerGroup()
    {
        broker.SkipWithoutDocker();
        await using var world = new World(broker, await broker.CreateDatabaseAsync());
        await broker.CreateTopicAsync(world.Topic);
        Send(world.Topic, abort: false, "n1", "n2");
        await ReadUntilAsync(world, () => CaughtUp(world), "the rebuild");
        // Resumed, not rebuilt: the batch saves the position after n3, the end the one past its commit marker.
        Send(world.Topic, abort: false, "n3");
        await ReadUntilAsync(world, () => CaughtUp(world) && world.Graph.HeldBy(world.UseCase).ContainsKey("n3"), "the resumed read");

        // Stopping the reader commits what it stored.
        using var consumer = new ConsumerBuilder<Ignore, Ignore>(new ConsumerConfig
        {
            BootstrapServers = broker.Address,
            GroupId = world.Options.ConsumerGroup("graph-current"),
        }).Build();
        var partition = new TopicPartition(world.Topic, 0);
        var end = consumer.QueryWatermarkOffsets(partition, TimeSpan.FromSeconds(10)).High.Value;
        (await world.CheckpointAsync())!.NextOffset.ShouldBe(end);
        // The group shows no lag.
        consumer.Committed([partition], TimeSpan.FromSeconds(10)).Single().Offset.Value.ShouldBe(end);
    }

    [Fact]
    public async Task ABatch_IsNotCaughtUp_BeforeItIsApplied_AndCaughtUpOnceTheEndIsTheSavedPosition()
    {
        broker.SkipWithoutDocker();
        await using var world = new World(broker, await broker.CreateDatabaseAsync());
        await broker.CreateTopicAsync(world.Topic);
        Send(world.Topic, abort: false, "n1");

        var reader = world.Reader();
        await reader.StartAsync(Ct);
        try
        {
            await WaitUntilAsync(() => CaughtUp(world), "the rebuild");
            UseCaseReadProgress? beforeBatch = null;
            world.Graph.BeforeBatch = () =>
            {
                beforeBatch = world.ProgressOfUseCase;
                return Task.CompletedTask;
            };

            // Offsets: n1, commit, n2, n3, commit.
            Send(world.Topic, abort: false, "n2", "n3");
            await WaitUntilAsync(() => CaughtUp(world) && world.Graph.HeldBy(world.UseCase).ContainsKey("n3"), "the second transaction");

            beforeBatch.ShouldNotBeNull();
            beforeBatch.CaughtUp.ShouldBeFalse();
            (await world.CheckpointAsync())!.NextOffset.ShouldBe(5);
            world.Progress.Current.CaughtUp.ShouldBeTrue();
        }
        finally
        {
            await reader.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task AnInterruptedRebuild_ResumesAtItsPosition_InItsGeneration()
    {
        broker.SkipWithoutDocker();
        await using var world = new World(broker, await broker.CreateDatabaseAsync());
        await broker.CreateTopicAsync(world.Topic);
        // Offsets: n1, n2, commit. The rebuild applied n1 in generation 3 before it was interrupted.
        Send(world.Topic, abort: false, "n1", "n2");
        world.Graph.Hold(world.UseCase, "n1", 3);
        world.Graph.Hold(world.UseCase, "gone", 2);
        await using (var db = world.Database())
        {
            db.ConsumerCheckpoints.Add(new ConsumerCheckpoint
            {
                Topic = world.Topic, NextOffset = 1, TopicId = await broker.TopicIdAsync(world.Topic), Generation = 3, Rebuilding = true,
                ConsumerGroup = world.Options.ConsumerGroup("graph-current"), UpdatedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync(Ct);
        }

        await ReadUntilAsync(world, () => CaughtUp(world), "the rebuild");

        world.Graph.Events.ShouldBe(["apply n2 3", "sweep gone"]);
        world.Graph.HeldBy(world.UseCase).ShouldBe(new Dictionary<string, long> { ["n1"] = 3, ["n2"] = 3 }, ignoreOrder: true);
        var checkpoint = (await world.CheckpointAsync())!;
        (checkpoint.Generation, checkpoint.Rebuilding, checkpoint.NextOffset).ShouldBe((3L, false, 3L));
        // What the rebuild changed before the interruption is not known: the clients are told at its end.
        world.Notifier.Received(1).NotifyChanged(world.UseCase);
    }

    [Fact]
    public async Task UnreadMessagesOlderThanTheTombstoneRetention_AreRebuiltUnderAHigherGeneration()
    {
        broker.SkipWithoutDocker();
        await using var world = new World(broker, await broker.CreateDatabaseAsync());
        await broker.CreateTopicAsync(world.Topic, new Dictionary<string, string>(GraphTopics.StateConfigs));
        SendWrittenAt(world.Topic, BeyondRetention.AddDays(-1), "n1");
        await ReadUntilAsync(world, () => CaughtUp(world), "the first read");

        SendWrittenAt(world.Topic, BeyondRetention, "-n1", "n2");
        await ReadUntilAsync(world, () => CaughtUp(world) && world.CheckpointAsync().Result?.Generation == 2, "the rebuild");

        world.Graph.HeldBy(world.UseCase).ShouldBe(new Dictionary<string, long> { ["n2"] = 2 });
    }

    [Fact]
    public async Task UnreadMessagesNewerThanTheTombstoneRetention_AreReadOn()
    {
        broker.SkipWithoutDocker();
        await using var world = new World(broker, await broker.CreateDatabaseAsync());
        await broker.CreateTopicAsync(world.Topic, new Dictionary<string, string>(GraphTopics.StateConfigs));
        SendWrittenAt(world.Topic, BeyondRetention, "n1");
        await ReadUntilAsync(world, () => CaughtUp(world), "the first read");

        Send(world.Topic, abort: false, "n2");
        await ReadUntilAsync(world, () => CaughtUp(world) && world.Graph.HeldBy(world.UseCase).ContainsKey("n2"), "the resumed read");

        world.Graph.Events.ShouldBe(["apply n1 1", "apply n2 1"]);
        (await world.CheckpointAsync())!.Generation.ShouldBe(1);
    }

    [Fact]
    public async Task APositionAtTheEnd_IsReadOn_HoweverOldTheMessages()
    {
        broker.SkipWithoutDocker();
        await using var world = new World(broker, await broker.CreateDatabaseAsync());
        await broker.CreateTopicAsync(world.Topic, new Dictionary<string, string>(GraphTopics.StateConfigs));
        SendWrittenAt(world.Topic, BeyondRetention, "n1");
        await ReadUntilAsync(world, () => CaughtUp(world), "the first read");

        // Not caught up until the second reader reaches the end.
        world.Progress.Restart();
        await ReadUntilAsync(world, () => CaughtUp(world), "the second read");

        world.Graph.Events.ShouldBe(["apply n1 1"]);
        var checkpoint = (await world.CheckpointAsync())!;
        (checkpoint.Generation, checkpoint.NextOffset).ShouldBe((1L, 1L));
    }

    [Fact]
    public async Task AnEmptyTopic_KeepsTheUseCase_UntilAMessageArrives()
    {
        broker.SkipWithoutDocker();
        await using var world = new World(broker, await broker.CreateDatabaseAsync());
        await broker.CreateTopicAsync(world.Topic);
        world.Graph.Hold(world.UseCase, "old", 0);

        var reader = world.Reader();
        await reader.StartAsync(Ct);
        try
        {
            // The end is reached without a message: nothing pending, still rebuilding, not caught up.
            await WaitUntilAsync(() => world.ProgressOfUseCase == new UseCaseReadProgress(0, 0, true, false), "the guard holds");
            await Task.Delay(TimeSpan.FromSeconds(2), Ct);
            world.ProgressOfUseCase.ShouldBe(new UseCaseReadProgress(0, 0, true, false));
            world.Graph.HeldBy(world.UseCase).ShouldBe(new Dictionary<string, long> { ["old"] = 0 });
            (await world.CheckpointAsync())!.Rebuilding.ShouldBeTrue();

            // The first message ends the rebuild.
            Send(world.Topic, abort: false, "n1");
            await WaitUntilAsync(() => CaughtUp(world), "the rebuild ends");
            world.Graph.HeldBy(world.UseCase).ShouldBe(new Dictionary<string, long> { ["n1"] = 1 });
        }
        finally
        {
            await reader.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task AnEmptyTopic_OfAUseCaseWithoutData_IsCaughtUpAtOnce()
    {
        broker.SkipWithoutDocker();
        await using var world = new World(broker, await broker.CreateDatabaseAsync());
        await broker.CreateTopicAsync(world.Topic);

        await ReadUntilAsync(world, () => CaughtUp(world), "caught up");

        world.ProgressOfUseCase.ShouldBe(new UseCaseReadProgress(0, 0, false, true));
        (await world.CheckpointAsync())!.Rebuilding.ShouldBeFalse();
        // Nothing changed: nobody is told.
        world.Notifier.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task TopicRecreatedShorterWhileReading_IsRebuilt()
    {
        broker.SkipWithoutDocker();
        await using var world = new World(broker, await broker.CreateDatabaseAsync());
        await broker.CreateTopicAsync(world.Topic);
        var old = Enumerable.Range(0, 600).Select(i => $"old{i:D4}").ToArray();
        string[] fresh = ["new0000"];
        // Several transactions, so that the client fetches the old topic a part at a time.
        foreach (var part in old.Chunk(100))
            Send(world.Topic, abort: false, part);

        // Holds the reader in its first batch. What it fetched of the old topic fills a tiny local
        // queue, so the client fetches nothing until the topic is recreated with fewer messages than
        // it read: the next fetch is out of range, the reader restarts and the topic id differs.
        var blocked = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        world.Graph.BeforeBatch = async () =>
        {
            blocked.TrySetResult();
            await release.Task;
        };
        world.Configure = config =>
        {
            config.QueuedMaxMessagesKbytes = 1;
            config.MaxPartitionFetchBytes = 1024;
        };

        var reader = world.Reader();
        await reader.StartAsync(Ct);
        try
        {
            await blocked.Task.WaitAsync(Wait, Ct);
            await broker.RecreateTopicAsync(world.Topic);
            Send(world.Topic, abort: false, fresh);
            release.TrySetResult();

            await WaitUntilAsync(
                () => CaughtUp(world) && world.Graph.HeldBy(world.UseCase).Keys.Order(StringComparer.Ordinal).SequenceEqual(fresh),
                "only the new topic is held");
            world.Graph.HeldBy(world.UseCase)["new0000"].ShouldBe(2);
            (await world.CheckpointAsync())!.TopicId.ShouldBe(await broker.TopicIdAsync(world.Topic));
        }
        finally
        {
            await reader.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task AMessageThatCannotBeRead_IsSkippedAlone_AndTheTopicIsReadOn()
    {
        broker.SkipWithoutDocker();
        await using var world = new World(broker, await broker.CreateDatabaseAsync());
        await broker.CreateTopicAsync(world.Topic);
        var valid = GraphJson.Serialize(new NodeState { NodeId = "n1", Classification = "c", Status = NodeStatus.Active, Version = 1, CausedBy = "b" });
        var unclassified = GraphJson.Serialize(new NodeState { NodeId = "n4", Classification = "", Status = NodeStatus.Active, Version = 1, CausedBy = "b" });
        // Offsets: n1, broken, a body of another node, n3, a node without classification, commit.
        SendRaw(world.Topic, abort: false,
            (GraphKeys.Node("n1"), valid),
            (GraphKeys.Node("n2"), "{not json"),
            (GraphKeys.Node("n2"), valid),
            (GraphKeys.Node("n3"), valid.Replace("\"n1\"", "\"n3\"", StringComparison.Ordinal)),
            (GraphKeys.Node("n4"), unclassified));

        await ReadUntilAsync(world, () => CaughtUp(world), "caught up");

        world.Graph.HeldBy(world.UseCase).ShouldBe(new Dictionary<string, long> { ["n1"] = 1, ["n3"] = 1 }, ignoreOrder: true);
        (await world.CheckpointAsync())!.NextOffset.ShouldBe(6);
        world.Progress.Current.LastError.ShouldBeNull();
    }

    [Fact]
    public async Task ATopicRecreatedShorter_WhileTheReaderWaits_IsRebuilt()
    {
        broker.SkipWithoutDocker();
        await using var world = new World(broker, await broker.CreateDatabaseAsync());
        await broker.CreateTopicAsync(world.Topic);
        Send(world.Topic, abort: false, "n1", "n2");

        var reader = world.Reader();
        await reader.StartAsync(Ct);
        try
        {
            await WaitUntilAsync(() => CaughtUp(world), "the first read");

            // Fewer messages than the position: the next fetch is out of range.
            await broker.RecreateTopicAsync(world.Topic);
            Send(world.Topic, abort: false, "n3");

            await WaitUntilAsync(
                () => CaughtUp(world) && world.Graph.HeldBy(world.UseCase).Keys.SequenceEqual(["n3"]),
                "the recreated topic is rebuilt");
            world.Graph.HeldBy(world.UseCase)["n3"].ShouldBe(2);
            (await world.CheckpointAsync())!.TopicId.ShouldBe(await broker.TopicIdAsync(world.Topic));
        }
        finally
        {
            await reader.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task ATopicRecreatedEmpty_WhileTheReaderWaits_KeepsTheUseCase_UntilAMessageArrives()
    {
        broker.SkipWithoutDocker();
        await using var world = new World(broker, await broker.CreateDatabaseAsync());
        await broker.CreateTopicAsync(world.Topic);
        Send(world.Topic, abort: false, "n1", "n2");

        var reader = world.Reader();
        await reader.StartAsync(Ct);
        try
        {
            await WaitUntilAsync(() => CaughtUp(world), "the first read");

            await broker.RecreateTopicAsync(world.Topic);
            await WaitUntilAsync(() => world.ProgressOfUseCase == new UseCaseReadProgress(0, 0, true, false), "the guard holds");
            world.Graph.HeldBy(world.UseCase).ShouldBe(new Dictionary<string, long> { ["n1"] = 1, ["n2"] = 1 }, ignoreOrder: true);

            Send(world.Topic, abort: false, "n3");
            await WaitUntilAsync(() => CaughtUp(world) && world.Graph.HeldBy(world.UseCase).Keys.SequenceEqual(["n3"]), "the rebuild ends");
            world.Graph.HeldBy(world.UseCase)["n3"].ShouldBe(2);
        }
        finally
        {
            await reader.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task ATopicDeleted_WhileTheReaderWaits_KeepsTheUseCase_AndIsReadOnceTheBrokerListsItAgain()
    {
        broker.SkipWithoutDocker();
        await using var world = new World(broker, await broker.CreateDatabaseAsync());
        await broker.CreateTopicAsync(world.Topic);
        Send(world.Topic, abort: false, "n1", "n2");

        var reader = world.Reader();
        await reader.StartAsync(Ct);
        try
        {
            await WaitUntilAsync(() => CaughtUp(world), "the first read");

            using (var admin = broker.Admin())
                await admin.DeleteTopicsAsync([world.Topic]);

            // The client reports the topic gone once topic.metadata.propagation.max.ms (30 s) has passed;
            // the reader then stops reading it, keeping the use case, and does not look for it on its own.
            await WaitUntilAsync(() => world.Progress.Current is { Listed: true } current && !current.UseCases.ContainsKey(world.UseCase),
                "the reader sees the topic gone");
            world.Graph.HeldBy(world.UseCase).ShouldBe(new Dictionary<string, long> { ["n1"] = 1, ["n2"] = 1 }, ignoreOrder: true);
            (await world.CheckpointAsync()).ShouldNotBeNull();
            world.RemovalNotifier.ReceivedCalls().ShouldBeEmpty();

            await broker.CreateTopicAsync(world.Topic);
            Send(world.Topic, abort: false, "n3");
            world.Assigned.AnswerEvery();
            await WaitUntilAsync(() => CaughtUp(world) && world.Graph.HeldBy(world.UseCase).Keys.SequenceEqual(["n3"]), "the topic is read again");
            world.Graph.HeldBy(world.UseCase)["n3"].ShouldBe(2);
        }
        finally
        {
            await reader.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task TheEnd_IsKnown_WithoutWaitingForAnEmptyFetchAnswer()
    {
        broker.SkipWithoutDocker();
        // The broker would hold an empty fetch for fetch.wait.max.ms (5 s); the end is known before.
        var quick = TimeSpan.FromSeconds(4.5);
        await using var world = new World(broker, await broker.CreateDatabaseAsync());
        await broker.CreateTopicAsync(world.Topic);
        Send(world.Topic, abort: false, "n1");

        var reader = world.Reader();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await reader.StartAsync(Ct);
        try
        {
            await WaitUntilAsync(() => CaughtUp(world), "the first read");
            clock.Elapsed.ShouldBeLessThan(quick);

            // Messages while the reader is at the end: applied without asking the broker anything.
            clock.Restart();
            Send(world.Topic, abort: false, "n2");
            await WaitUntilAsync(() => CaughtUp(world) && world.Graph.HeldBy(world.UseCase).ContainsKey("n2"), "the second transaction");
            clock.Elapsed.ShouldBeLessThan(quick);
            (await world.CheckpointAsync())!.NextOffset.ShouldBe(4);
        }
        finally
        {
            // Stopping does not wait for the fetch the broker holds.
            clock.Restart();
            await reader.StopAsync(CancellationToken.None);
            clock.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(10));
        }
    }

    [Fact]
    public async Task AUseCaseReportedBeforeItsTopicExists_IsReadOnceTheBrokerListsTheTopic()
    {
        broker.SkipWithoutDocker();
        await using var world = new World(broker, await broker.CreateDatabaseAsync()) { Projected = false };

        var reader = world.Reader();
        await reader.StartAsync(Ct);
        try
        {
            // Not known yet: nothing to read, caught up.
            await WaitUntilAsync(() => world.Progress.Current.CaughtUp, "the reader starts");
            world.ProgressOfUseCase.ShouldBeNull();

            // Looked for once, then not again on its own.
            world.UseCases.Upserted(world.UseCase);
            await Task.Delay(TimeSpan.FromSeconds(2), Ct);
            world.ProgressOfUseCase.ShouldBeNull();
            (await world.CheckpointAsync()).ShouldBeNull();

            await broker.CreateTopicAsync(world.Topic);
            Send(world.Topic, abort: false, "n1");
            world.Assigned.AnswerEvery();
            await WaitUntilAsync(() => CaughtUp(world) && world.Graph.HeldBy(world.UseCase).ContainsKey("n1"), "the topic is read");
        }
        finally
        {
            await reader.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task AUseCaseNotAssigned_IsNotRead_AndOneNoLongerAssigned_IsNoLongerRead_KeepingWhatItRead()
    {
        broker.SkipWithoutDocker();
        await using var world = new World(broker, await broker.CreateDatabaseAsync());
        world.Assigned.Answer([]);
        await broker.CreateTopicAsync(world.Topic);
        Send(world.Topic, abort: false, "n1");

        var reader = world.Reader();
        await reader.StartAsync(Ct);
        try
        {
            await WaitUntilAsync(() => world.Progress.Current.CaughtUp, "the reader starts");
            await Task.Delay(TimeSpan.FromSeconds(2), Ct);
            world.ProgressOfUseCase.ShouldBeNull();
            world.Graph.Events.ShouldBeEmpty();

            world.Assigned.Answer(world.UseCase);
            await WaitUntilAsync(() => CaughtUp(world) && world.Graph.HeldBy(world.UseCase).ContainsKey("n1"), "the assigned use case is read");

            world.Assigned.Answer([]);
            await WaitUntilAsync(() => world.ProgressOfUseCase is null, "the reader stops reading the use case");
            Send(world.Topic, abort: false, "n2");
            await Task.Delay(TimeSpan.FromSeconds(2), Ct);
            world.Graph.HeldBy(world.UseCase).Keys.ShouldBe(["n1"]);
            (await world.CheckpointAsync())!.NextOffset.ShouldBe(2);
            world.RemovalNotifier.ReceivedCalls().ShouldBeEmpty();
        }
        finally
        {
            await reader.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task AUseCaseNotKnown_IsNotRead()
    {
        broker.SkipWithoutDocker();
        await using var world = new World(broker, await broker.CreateDatabaseAsync()) { Projected = false };
        await broker.CreateTopicAsync(world.Topic);
        Send(world.Topic, abort: false, "n1");

        var reader = world.Reader();
        await reader.StartAsync(Ct);
        try
        {
            await WaitUntilAsync(() => world.Progress.Current.CaughtUp, "the reader starts");
            await Task.Delay(TimeSpan.FromSeconds(2), Ct);
            world.ProgressOfUseCase.ShouldBeNull();
            world.Graph.Events.ShouldBeEmpty();
        }
        finally
        {
            await reader.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task ADeletedUseCase_IsNoLongerRead_AndTakenOutOfTheGraph_WithItsCheckpointAndBoards()
    {
        broker.SkipWithoutDocker();
        await using var world = new World(broker, await broker.CreateDatabaseAsync());
        await broker.CreateTopicAsync(world.Topic);
        Send(world.Topic, abort: false, "n1", "n2");

        var reader = world.Reader();
        await reader.StartAsync(Ct);
        try
        {
            await WaitUntilAsync(() => CaughtUp(world), "the first read");

            world.UseCases.Deleted(world.UseCase);
            await WaitUntilAsync(
                () => world.Graph.HeldBy(world.UseCase).Count == 0 && world.CheckpointAsync().Result is null && world.ProgressOfUseCase is null,
                "the use case is taken out");
            world.Graph.Events.ShouldContain("sweep n1");
            world.RemovalNotifier.Received().NotifyChanged(world.UseCase);
            await world.Positions.Received(1).DeleteUseCase(world.UseCase, Arg.Any<CancellationToken>());

            // What the topic gets now is not read.
            Send(world.Topic, abort: false, "n3");
            await Task.Delay(TimeSpan.FromSeconds(3), Ct);
            world.Graph.HeldBy(world.UseCase).ShouldBeEmpty();
            world.Graph.Events.ShouldNotContain(e => e.StartsWith("apply n3", StringComparison.Ordinal));

            // Created again under the id: read from the start.
            world.UseCases.Upserted(world.UseCase);
            await WaitUntilAsync(() => CaughtUp(world) && world.Graph.HeldBy(world.UseCase).Count == 3, "the use case is read again");
        }
        finally
        {
            await reader.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task ADeletedUseCase_NotCleanedUpYet_IsTakenOutAtStart_AndNotRead()
    {
        broker.SkipWithoutDocker();
        await using var world = new World(broker, await broker.CreateDatabaseAsync());
        await broker.CreateTopicAsync(world.Topic);
        Send(world.Topic, abort: false, "n1");
        await ReadUntilAsync(world, () => CaughtUp(world), "the first read");
        await using (var db = world.Database())
        {
            db.DeletedUseCases.Add(new DeletedUseCase { UseCaseId = world.UseCase });
            await db.SaveChangesAsync(Ct);
        }

        var reader = world.Reader();
        await reader.StartAsync(Ct);
        try
        {
            await WaitUntilAsync(
                () => world.Graph.HeldBy(world.UseCase).Count == 0 && world.CheckpointAsync().Result is null,
                "the use case is taken out");
            await WaitUntilAsync(() => world.Progress.Current.CaughtUp, "the reader is caught up");
            world.ProgressOfUseCase.ShouldBeNull();
            await using var db = world.Database();
            (await db.DeletedUseCases.SingleAsync(d => d.UseCaseId == world.UseCase, Ct)).CleanedAt.ShouldNotBeNull();
        }
        finally
        {
            await reader.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task APositionMovedByAnotherReader_FailsTheBatch_AndTheReaderStartsOverFromTheDatabase()
    {
        broker.SkipWithoutDocker();
        await using var world = new World(broker, await broker.CreateDatabaseAsync());
        await broker.CreateTopicAsync(world.Topic);
        Send(world.Topic, abort: false, "n1");

        var reader = world.Reader();
        await reader.StartAsync(Ct);
        try
        {
            await WaitUntilAsync(() => CaughtUp(world), "the first read");

            // Another reader on the same database moved the position back to the start.
            await using (var db = world.Database())
                await db.ConsumerCheckpoints.Where(c => c.Topic == world.Topic).ExecuteUpdateAsync(c => c.SetProperty(p => p.NextOffset, 0L), Ct);
            Send(world.Topic, abort: false, "n2");

            string? error = null;
            await WaitUntilAsync(() =>
            {
                error ??= world.Progress.Current.LastError;
                return error is not null && CaughtUp(world) && world.Progress.Current.LastError is null;
            }, "the reader fails, starts over and catches up");

            error.ShouldNotBeNull().ShouldContain("Another reader moved the read position");
            // Offsets: n1, commit, n2, commit; read again from where the database says.
            world.Graph.Events.ShouldBe(["apply n1 1", "apply n2 1", "apply n1 1", "apply n2 1"]);
            (await world.CheckpointAsync())!.NextOffset.ShouldBe(4);
        }
        finally
        {
            await reader.StopAsync(CancellationToken.None);
        }
    }
}

/// <summary>The client settings of the state topic reader, as the reading rules ask.</summary>
public sealed class GraphChangesConsumerConfigTests
{
    [Fact]
    public void TheReader_ReadsCommitted_FromTheDatabasePosition_WithItsGroupAsClientId_AndHoldsAFetchWithoutBackoff()
    {
        var config = Reader().CreateConsumerConfig();

        (config.BootstrapServers, config.GroupId, config.ClientId).ShouldBe(("broker:9092", "core-instance.graph-current", "core-instance.graph-current"));
        config.IsolationLevel.ShouldBe(IsolationLevel.ReadCommitted);
        config.AutoOffsetReset.ShouldBe(AutoOffsetReset.Error);
        config.EnablePartitionEof.ShouldBe(true);
        config.EnableAutoOffsetStore.ShouldBe(false);
        config.EnableAutoCommit.ShouldBe(true);
        config.FetchQueueBackoffMs.ShouldBe(0);
        config.FetchWaitMaxMs.ShouldBe(5000);
        config.FetchMaxBytes.ShouldBe(KafkaOptions.FetchMaxBytes);
    }

    [Fact]
    public void TheSettingsTheReadingRulesDependOn_CannotBeChanged_OtherSettingsCan()
    {
        var config = Reader(config =>
        {
            config.BootstrapServers = "other:9092";
            config.GroupId = config.ClientId = "other";
            config.IsolationLevel = IsolationLevel.ReadUncommitted;
            config.AutoOffsetReset = AutoOffsetReset.Earliest;
            config.EnablePartitionEof = false;
            config.EnableAutoOffsetStore = true;
            config.FetchQueueBackoffMs = 1000;
            config.FetchWaitMaxMs = 30_000;
            config.QueuedMaxMessagesKbytes = 1;
        }).CreateConsumerConfig();

        (config.BootstrapServers, config.GroupId, config.ClientId).ShouldBe(("broker:9092", "core-instance.graph-current", "core-instance.graph-current"));
        config.IsolationLevel.ShouldBe(IsolationLevel.ReadCommitted);
        config.AutoOffsetReset.ShouldBe(AutoOffsetReset.Error);
        config.EnablePartitionEof.ShouldBe(true);
        config.EnableAutoOffsetStore.ShouldBe(false);
        config.FetchQueueBackoffMs.ShouldBe(0);
        config.FetchWaitMaxMs.ShouldBe(5000);
        config.QueuedMaxMessagesKbytes.ShouldBe(1);
    }

    private static GraphChangesConsumer Reader(Action<ConsumerConfig>? configure = null)
    {
        var options = new KafkaOptions { Address = "broker:9092", ClientId = "core-instance" };
        var scopes = Substitute.For<IServiceScopeFactory>();
        var removal = new UseCaseGraphRemoval(scopes, Substitute.For<IGraphChangeNotifier>(), NullLogger<UseCaseGraphRemoval>.Instance);
        return new GraphChangesConsumer(
            scopes, Microsoft.Extensions.Options.Options.Create(options), new GraphChangesProgress(), new StateTopicUseCases(),
            Substitute.For<IAssignedUseCases>(), new UseCaseCleanup(scopes, removal, NullLogger<UseCaseCleanup>.Instance), removal,
            new RebuildChanges(), Substitute.For<IGraphChangeNotifier>(), NullLogger<GraphChangesConsumer>.Instance)
        {
            Configure = configure,
        };
    }
}
