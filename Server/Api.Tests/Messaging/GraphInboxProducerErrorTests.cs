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
using Gaeco.Instance.Api.Services;
using Gaeco.Instance.Api.Tests.TestData;
using Gaeco.Instance.Domain.Models.Messaging;
using NSubstitute;
using Shouldly;
using static Gaeco.Instance.Api.Tests.TestData.SubstituteProducers;

namespace Gaeco.Instance.Api.Tests.Messaging;

/// <summary>
/// How the inbox producer handles the errors of its transactions: a retriable commit is committed
/// again, a transaction that requires an abort is aborted and redone, and after a fatal error or a
/// failed abort the outcome is unknown, so the producer is recreated and the error thrown.
/// </summary>
public sealed class GraphInboxProducerErrorTests
{
    private static readonly Guid UseCase = Guid.Parse("6f1c0000-0000-0000-0000-00000000000b");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly SubstituteProducers _kafka = new();

    /// <summary>The batch id of an outbox message as the inbox events carry it.</summary>
    private static string? BatchIdOf(OutboxMessage message) => message.BatchId?.ToString("D");

    private static async Task<OutboxMessage> BatchAsync()
    {
        var (writer, outbox) = RecordingOutbox.Writer();
        writer.UpsertNode(UseCase, GraphActor.None, "n1", "Building", values: null, basedOn: null);
        writer.UpsertRelation(UseCase, GraphActor.None, new GraphRelation("n1", "p", "n2"), basedOn: null);
        await writer.SaveAsync(Ct);
        return outbox.Messages.Single();
    }

    private static async Task<OutboxMessage> SingleChangeAsync()
    {
        var (writer, outbox) = RecordingOutbox.Writer();
        writer.UpsertNode(UseCase, GraphActor.None, "n1", "Building", values: null, basedOn: null);
        await writer.SaveAsync(Ct);
        return outbox.Messages.Single();
    }

    [Fact]
    public async Task A_retriable_commit_error_commits_the_same_transaction_again_without_aborting()
    {
        var batch = await BatchAsync();
        var producer = _kafka.Add();
        var commits = 0;
        producer.When(p => p.CommitTransaction(Arg.Any<TimeSpan>())).Do(_ =>
        {
            if (++commits == 1)
                throw Retriable();
        });
        using var inbox = _kafka.Inbox();

        await inbox.PublishAsync(batch, Ct);

        producer.Received(1).BeginTransaction();
        producer.Received(2).CommitTransaction(Arg.Any<TimeSpan>());
        producer.DidNotReceive().AbortTransaction(Arg.Any<TimeSpan>());
        Bodies(producer).Count.ShouldBe(3);
        Bodies(producer).ShouldAllBe(body => body.BatchId == BatchIdOf(batch));
        _kafka.Built.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Commits_that_keep_failing_leave_the_outcome_unknown_so_the_producer_is_recreated_without_an_abort()
    {
        var batch = await BatchAsync();
        var failing = _kafka.Add();
        failing.When(p => p.CommitTransaction(Arg.Any<TimeSpan>())).Throw(Retriable());
        var next = _kafka.Add();
        using var inbox = _kafka.Inbox();

        await Should.ThrowAsync<KafkaRetriableException>(() => inbox.PublishAsync(batch, Ct));

        failing.Received(GraphInboxProducer.CommitAttempts).CommitTransaction(Arg.Any<TimeSpan>());
        failing.DidNotReceive().AbortTransaction(Arg.Any<TimeSpan>());
        failing.Received(1).Dispose();

        await inbox.PublishAsync(batch, Ct);
        next.Received(1).InitTransactions(Arg.Any<TimeSpan>());
        next.Received(1).CommitTransaction(Arg.Any<TimeSpan>());
    }

    [Fact]
    public async Task A_transaction_that_requires_an_abort_is_aborted_and_redone_under_a_new_batch_id()
    {
        var batch = await BatchAsync();
        var aborted = _kafka.Add();
        aborted.When(p => p.CommitTransaction(Arg.Any<TimeSpan>())).Throw(RequiresAbort());
        var redone = _kafka.Add();
        using var inbox = _kafka.Inbox();

        await inbox.PublishAsync(batch, Ct);

        aborted.Received(1).AbortTransaction(Arg.Any<TimeSpan>());
        aborted.Received(1).Dispose();
        Bodies(aborted).ShouldAllBe(body => body.BatchId == BatchIdOf(batch));

        redone.Received(1).InitTransactions(Arg.Any<TimeSpan>());
        redone.Received(1).CommitTransaction(Arg.Any<TimeSpan>());
        var bodies = Bodies(redone);
        bodies.Select(body => body.GetType()).ShouldBe([typeof(NodeUpserted), typeof(RelationUpserted), typeof(BatchCompleted)]);
        var batchId = bodies[0].BatchId;
        batchId.ShouldNotBeNull();
        batchId.ShouldNotBe(BatchIdOf(batch));
        bodies.ShouldAllBe(body => body.BatchId == batchId);
    }

    [Fact]
    public async Task A_single_change_is_redone_with_its_event_id()
    {
        var change = await SingleChangeAsync();
        var aborted = _kafka.Add();
        aborted.When(p => p.CommitTransaction(Arg.Any<TimeSpan>())).Throw(RequiresAbort());
        var redone = _kafka.Add();
        using var inbox = _kafka.Inbox();

        await inbox.PublishAsync(change, Ct);

        var message = Produced(redone).ShouldHaveSingleItem();
        Header(message, GraphHeaders.Id).ShouldBe(change.Events[0].Id);
        Bodies(redone).ShouldHaveSingleItem().BatchId.ShouldBeNull();
    }

    [Fact]
    public async Task A_transaction_the_broker_keeps_asking_to_abort_is_given_up_after_the_last_attempt()
    {
        var batch = await BatchAsync();
        var producers = Enumerable.Range(0, GraphInboxProducer.Attempts).Select(_ => _kafka.Add()).ToList();
        foreach (var producer in producers)
            producer.When(p => p.CommitTransaction(Arg.Any<TimeSpan>())).Throw(RequiresAbort());
        using var inbox = _kafka.Inbox();

        await Should.ThrowAsync<KafkaTxnRequiresAbortException>(() => inbox.PublishAsync(batch, Ct));

        _kafka.Built.Count.ShouldBe(GraphInboxProducer.Attempts);
        producers.ShouldAllBe(producer => producer.ReceivedCalls().Any(call => call.GetMethodInfo().Name == nameof(IProducer<string, string>.AbortTransaction)));
        Bodies(producers[0]).Select(body => body.BatchId).Distinct().ShouldBe([BatchIdOf(batch)]);
        producers.Select(producer => Bodies(producer)[0].BatchId).Distinct().Count().ShouldBe(GraphInboxProducer.Attempts);
    }

    [Fact]
    public async Task A_fatal_error_recreates_the_producer_without_an_abort_and_is_thrown()
    {
        var batch = await BatchAsync();
        var fenced = _kafka.Add();
        fenced.When(p => p.CommitTransaction(Arg.Any<TimeSpan>())).Throw(Fatal());
        var next = _kafka.Add();
        using var inbox = _kafka.Inbox();

        var thrown = await Should.ThrowAsync<KafkaException>(() => inbox.PublishAsync(batch, Ct));

        thrown.Error.IsFatal.ShouldBeTrue();
        fenced.DidNotReceive().AbortTransaction(Arg.Any<TimeSpan>());
        fenced.Received(1).Dispose();
        _kafka.Built.ShouldHaveSingleItem();

        await inbox.PublishAsync(batch, Ct);
        next.Received(1).InitTransactions(Arg.Any<TimeSpan>());
        next.Received(1).CommitTransaction(Arg.Any<TimeSpan>());
    }

    [Fact]
    public async Task A_failed_abort_is_handled_like_a_fatal_error()
    {
        var batch = await BatchAsync();
        var producer = _kafka.Add();
        producer.When(p => p.CommitTransaction(Arg.Any<TimeSpan>())).Throw(RequiresAbort());
        producer.When(p => p.AbortTransaction(Arg.Any<TimeSpan>())).Throw(Fatal());
        var next = _kafka.Add();
        using var inbox = _kafka.Inbox();

        var thrown = await Should.ThrowAsync<KafkaException>(() => inbox.PublishAsync(batch, Ct));

        thrown.Error.IsFatal.ShouldBeTrue();
        producer.Received(1).Dispose();
        _kafka.Built.ShouldHaveSingleItem();

        await inbox.PublishAsync(batch, Ct);
        next.Received(1).InitTransactions(Arg.Any<TimeSpan>());
    }
}
