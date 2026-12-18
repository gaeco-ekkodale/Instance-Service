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
using Gaeco.Instance.Api.Messaging;
using Gaeco.Instance.Api.Options;
using Gaeco.Instance.Api.Services;
using Gaeco.Instance.Api.Tests.TestData;
using Gaeco.Instance.Domain.Models.Messaging;
using Gaeco.Instance.Infrastructure.Repositories;
using Gaeco.Instance.Domain.Repositories;
using Gaeco.Instance.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;
using System.Text;

namespace Gaeco.Instance.Api.Tests.Messaging;

/// <summary>
/// The outbox against a real broker and database: a single change is one message, a change batch one
/// Kafka transaction ending with <c>BatchCompleted</c>, an aborted attempt is never seen, a message is
/// deleted only once its transaction is committed, and the next attempt has a new batch id.
/// </summary>
[Collection(nameof(BrokerCollection))]
public sealed class GraphInboxTests(BrokerFixture broker)
{
    private static readonly Guid UseCase = Guid.Parse("6f1c0000-0000-0000-0000-00000000000a");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static GraphInboxProducer Producer(KafkaOptions options) =>
        new(NullLogger<GraphInboxProducer>.Instance, Microsoft.Extensions.Options.Options.Create(options));

    /// <summary>The outbox message of one request with the given changes, as the writer records it.</summary>
    /// <summary>The batch id of an outbox message as the inbox events carry it.</summary>
    private static string? BatchIdOf(OutboxMessage message) => message.BatchId?.ToString("D");

    private static async Task<OutboxMessage> RecordedAsync(Action<GraphChangeWriter> changes)
    {
        var (writer, outbox) = RecordingOutbox.Writer();
        changes(writer);
        await writer.SaveAsync(Ct);
        return outbox.Messages.Single();
    }

    private static string Header(ConsumeResult<string?, string?> result, string name) =>
        Encoding.UTF8.GetString(result.Message.Headers.GetLastBytes(name));

    [Fact]
    public async Task A_change_batch_is_one_transaction_whose_events_carry_the_batch_id_and_end_with_BatchCompleted()
    {
        broker.SkipWithoutDocker();
        var options = broker.Options();
        await broker.CreateTopicAsync(options.GraphInbox);
        var message = await RecordedAsync(writer =>
        {
            writer.UpsertNode(UseCase, new GraphActor("user-1"), "n1", "Building", new Dictionary<string, string?> { ["Name"] = "RIVERSIDE" }, basedOn: null);
            writer.UpsertRelation(UseCase, new GraphActor("user-1"), new GraphRelation("n1", "p", "n2"), basedOn: 4);
        });
        using var producer = Producer(options);

        await producer.PublishAsync(message, Ct);

        var read = broker.ReadAll(options.GraphInbox);
        read.Select(r => Header(r, GraphHeaders.Type)).ShouldBe(
            [GraphEventTypes.NodeUpserted, GraphEventTypes.RelationUpserted, GraphEventTypes.BatchCompleted]);
        read.Take(2).Select(r => Header(r, GraphHeaders.Id)).ShouldBe(message.Events.Select(e => e.Id));
        read.ShouldAllBe(r => r.Message.Key == options.Module && Header(r, GraphHeaders.Source) == options.ClientId);

        var bodies = read.Select(r => GraphJson.DeserializeInbox(Header(r, GraphHeaders.Type), r.Message.Value!)!).ToList();
        bodies.ShouldAllBe(body => body.BatchId == BatchIdOf(message) && body.UseCaseId == UseCase && body.Source == null);
        ((BatchCompleted)bodies[2]).Mode.ShouldBe(BatchMode.Changes);
        bodies[1].BasedOn.ShouldBe(4);

        // Three events and the marker that committed them.
        using var consumer = new ConsumerBuilder<Ignore, Ignore>(new ConsumerConfig { BootstrapServers = broker.Address, GroupId = "watermarks" }).Build();
        consumer.QueryWatermarkOffsets(new TopicPartition(options.GraphInbox, 0), TimeSpan.FromSeconds(10)).High.Value.ShouldBe(4);
    }

    [Fact]
    public async Task A_single_change_is_one_message_without_a_batch_whose_ce_id_is_its_event_id()
    {
        broker.SkipWithoutDocker();
        var options = broker.Options();
        await broker.CreateTopicAsync(options.GraphInbox);
        var message = await RecordedAsync(writer =>
            writer.UpsertNode(UseCase, GraphActor.None, "n1", "Building", values: null, basedOn: 2, NodeStatus.Archived));
        using var producer = Producer(options);

        await producer.PublishAsync(message, Ct);

        var read = broker.ReadAll(options.GraphInbox).ShouldHaveSingleItem();
        Header(read, GraphHeaders.Id).ShouldBe(message.Events[0].Id);
        var body = GraphJson.Deserialize<NodeUpserted>(read.Message.Value!)!;
        (body.BatchId, body.Status, body.BasedOn).ShouldBe((null, NodeStatus.Archived, 2L));
    }

    [Fact]
    public async Task An_attempt_that_fails_is_aborted_and_never_seen_and_the_producer_goes_on()
    {
        broker.SkipWithoutDocker();
        var options = broker.Options();
        // The broker refuses the second event of the batch.
        await broker.CreateTopicAsync(options.GraphInbox, new Dictionary<string, string> { ["max.message.bytes"] = "4096" });
        var tooLarge = string.Concat(Enumerable.Range(0, 400).Select(_ => Guid.NewGuid().ToString("N")));
        var failing = await RecordedAsync(writer =>
        {
            writer.UpsertNode(UseCase, GraphActor.None, "n1", "Building", values: null, basedOn: null);
            writer.UpsertNode(UseCase, GraphActor.None, "n2", "Building", new Dictionary<string, string?> { ["Name"] = tooLarge }, basedOn: null);
        });
        var next = await RecordedAsync(writer => writer.UpsertNode(UseCase, GraphActor.None, "n3", "Building", values: null, basedOn: null));
        using var producer = Producer(options);

        await Should.ThrowAsync<KafkaException>(() => producer.PublishAsync(failing, Ct));
        await producer.PublishAsync(next, Ct);

        var read = broker.ReadAll(options.GraphInbox).ShouldHaveSingleItem();
        GraphJson.Deserialize<NodeUpserted>(read.Message.Value!)!.NodeId.ShouldBe("n3");
    }

    [Fact]
    public async Task The_outbox_deletes_a_published_message_and_gives_a_failed_batch_a_new_id()
    {
        broker.SkipWithoutDocker();
        var options = broker.Options();
        await broker.CreateTopicAsync(options.GraphInbox);
        var batch = await RecordedAsync(writer =>
        {
            writer.UpsertNode(UseCase, GraphActor.None, "n1", "Building", values: null, basedOn: null);
            writer.UpsertRelation(UseCase, GraphActor.None, new GraphRelation("n1", "p", "n2"), basedOn: null);
        });
        await using (var db = broker.Database())
        {
            await db.OutboxMessages.ExecuteDeleteAsync(Ct);
            var store = new GraphOutboxStore(db);
            store.Add(batch);
            await store.SaveAsync(Ct);
        }

        // A failed attempt: the message stays, with a new batch id.
        await using (var db = broker.Database())
            await Should.ThrowAsync<InvalidOperationException>(() =>
                new GraphOutboxStore(db).PublishNext((_, _) => throw new InvalidOperationException("broker down"), Ct));
        string retried;
        await using (var db = broker.Database())
            retried = BatchIdOf(await db.OutboxMessages.SingleAsync(Ct))!;
        retried.ShouldNotBe(BatchIdOf(batch));

        // The next attempt is published under that id and leaves the outbox empty.
        using var producer = Producer(options);
        await using (var db = broker.Database())
        {
            var store = new GraphOutboxStore(db);
            (await store.PublishNext(producer.PublishAsync, Ct)).ShouldBe(OutboxPublishResult.Published);
            (await store.PublishNext(producer.PublishAsync, Ct)).ShouldBe(OutboxPublishResult.Empty);
            (await store.CountPending(Ct)).ShouldBe(0);
        }

        var read = broker.ReadAll(options.GraphInbox);
        read.Count.ShouldBe(3);
        read.Select(r => GraphJson.DeserializeInbox(Header(r, GraphHeaders.Type), r.Message.Value!)!.BatchId).ShouldAllBe(id => id == retried);
    }

    [Fact]
    public async Task The_outbox_is_busy_while_another_replica_publishes_and_empty_once_that_one_is_done()
    {
        broker.SkipWithoutDocker();
        await OnlyInOutboxAsync();

        // One replica publishes and holds the lock until the broker answers.
        var publishing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var first = broker.Database();
        var published = new GraphOutboxStore(first).PublishNext(async (_, _) =>
        {
            publishing.SetResult();
            await answer.Task;
        }, Ct);
        await publishing.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);

        await using var second = broker.Database();
        var store = new GraphOutboxStore(second);
        (await store.PublishNext((_, _) => throw new InvalidOperationException("not this replica's turn"), Ct))
            .ShouldBe(OutboxPublishResult.Busy);

        answer.SetResult();
        (await published).ShouldBe(OutboxPublishResult.Published);
        (await store.PublishNext((_, _) => throw new InvalidOperationException("nothing left"), Ct))
            .ShouldBe(OutboxPublishResult.Empty);
    }

    [Fact]
    public async Task The_outbox_deletes_a_message_once_after_a_commit_that_succeeded_on_its_second_try()
    {
        broker.SkipWithoutDocker();
        var batch = await OnlyInOutboxAsync();
        var kafka = new SubstituteProducers();
        var confluent = kafka.Add();
        var commits = 0;
        confluent.When(p => p.CommitTransaction(Arg.Any<TimeSpan>())).Do(_ =>
        {
            if (++commits == 1)
                throw SubstituteProducers.Retriable();
        });
        using var producer = kafka.Inbox();
        await using var services = OutboxServices();
        var worker = Worker(services, producer);

        await worker.PublishAsync(Ct);

        confluent.Received(1).BeginTransaction();
        confluent.Received(2).CommitTransaction(Arg.Any<TimeSpan>());
        SubstituteProducers.Bodies(confluent).ShouldAllBe(body => body.BatchId == BatchIdOf(batch));
        await using var db = broker.Database();
        (await db.OutboxMessages.CountAsync(Ct)).ShouldBe(0);
    }

    [Fact]
    public async Task The_outbox_keeps_a_message_whose_outcome_is_unknown_and_the_next_cycle_sends_it_under_a_new_batch_id()
    {
        broker.SkipWithoutDocker();
        var batch = await OnlyInOutboxAsync();
        var kafka = new SubstituteProducers();
        var fenced = kafka.Add();
        fenced.When(p => p.CommitTransaction(Arg.Any<TimeSpan>())).Throw(SubstituteProducers.Fatal());
        var next = kafka.Add();
        using var producer = kafka.Inbox();
        await using var services = OutboxServices();
        var worker = Worker(services, producer);

        await Should.ThrowAsync<KafkaException>(() => worker.PublishAsync(Ct));

        fenced.DidNotReceive().AbortTransaction(Arg.Any<TimeSpan>());
        string retried;
        await using (var db = broker.Database())
            retried = BatchIdOf(await db.OutboxMessages.SingleAsync(Ct))!;
        retried.ShouldNotBe(BatchIdOf(batch));

        await worker.PublishAsync(Ct);

        next.Received(1).InitTransactions(Arg.Any<TimeSpan>());
        SubstituteProducers.Bodies(next).ShouldAllBe(body => body.BatchId == retried);
        await using (var db = broker.Database())
            (await db.OutboxMessages.CountAsync(Ct)).ShouldBe(0);
    }

    /// <summary>Empties the outbox and records a change batch in it.</summary>
    private async Task<OutboxMessage> OnlyInOutboxAsync()
    {
        var batch = await RecordedAsync(writer =>
        {
            writer.UpsertNode(UseCase, GraphActor.None, "n1", "Building", values: null, basedOn: null);
            writer.UpsertRelation(UseCase, GraphActor.None, new GraphRelation("n1", "p", "n2"), basedOn: null);
        });
        await using var db = broker.Database();
        await db.OutboxMessages.ExecuteDeleteAsync(Ct);
        var store = new GraphOutboxStore(db);
        store.Add(batch);
        await store.SaveAsync(Ct);
        return batch;
    }

    private ServiceProvider OutboxServices()
    {
        var services = new ServiceCollection();
        services.AddDbContext<InstanceServiceDbContext>(o => o.UseNpgsql(broker.ConnectionString));
        services.AddScoped<IGraphOutboxStore, GraphOutboxStore>();
        return services.BuildServiceProvider();
    }

    private static GraphOutboxWorker Worker(ServiceProvider services, IGraphInboxProducer producer) =>
        new(services.GetRequiredService<IServiceScopeFactory>(), new GraphOutboxSignal(), producer,
            new GraphOutboxProgress(), NullLogger<GraphOutboxWorker>.Instance);

    [Fact]
    public async Task The_outbox_worker_initializes_the_producer_at_its_start_which_aborts_what_a_crashed_instance_left_open()
    {
        broker.SkipWithoutDocker();
        var options = broker.Options();
        await broker.CreateTopicAsync(options.GraphInbox);
        await using (var db = broker.Database())
            await db.OutboxMessages.ExecuteDeleteAsync(Ct);

        // A crashed instance left its transaction open; read_committed readers stop in front of it,
        // also for what another producer committed after it.
        using var crashed = new ProducerBuilder<string, string>(new ProducerConfig
        {
            BootstrapServers = broker.Address,
            TransactionalId = options.InboxTransactionalId,
            TransactionTimeoutMs = 120_000,
        }).Build();
        crashed.InitTransactions(TimeSpan.FromSeconds(30));
        crashed.BeginTransaction();
        crashed.Produce(options.GraphInbox, new Message<string, string> { Key = "left-open", Value = "{}" });
        crashed.Flush(TimeSpan.FromSeconds(30));
        broker.ProduceTransaction(options.GraphInbox, abort: false, "committed");
        broker.ReadAll(options.GraphInbox).ShouldBeEmpty();

        await using var services = OutboxServices();
        using var producer = Producer(options);
        var worker = Worker(services, producer);

        // The outbox is empty: only the initialization at the start ends the open transaction,
        // long before the broker's timeout would.
        await worker.StartAsync(Ct);
        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(20);
            List<ConsumeResult<string?, string?>> read;
            while ((read = broker.ReadAll(options.GraphInbox)).Count == 0)
                DateTime.UtcNow.ShouldBeLessThan(deadline, "the open transaction still holds back the inbox");
            read.ShouldHaveSingleItem().Message.Key.ShouldBe("committed");
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }
}
