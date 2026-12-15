// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Graph.Contracts;
using Gaeco.Instance.Api.Services;
using Gaeco.Instance.Domain.Models.Graph;
using Gaeco.Instance.Domain.Repositories;
using Gaeco.Instance.Infrastructure.Repositories;
using System.Diagnostics;

namespace Gaeco.Instance.Api.Messaging.Consumers;

/// <summary>
/// Applies a batch of messages of the state topics to the graph.
/// </summary>
/// <remarks>
/// The messages are applied one after the other, in offset order. Their writes and deletions are
/// staged and written together at the end; a message that reverses something staged has that
/// written first. If writing the batch fails, its messages are applied again one by one, each written
/// before the next, which finds the message that fails and gets the ones before it through.
/// <para/>
/// There is no transaction around the batch: the graph lives in ArcadeDB, outside any PostgreSQL
/// transaction. The writes are upserts and a node state older than the stored one is skipped, so a
/// batch that is written in part, or redelivered, is applied again without changing anything.
/// <para/>
/// A message that cannot be decoded, or of an unknown event type, is logged and passed over (see
/// <see cref="Read"/>): nothing about it improves on a retry, and it would hold up its partition. So is a
/// state on the topic of a deleted use case, which would hold its nodes for no one; its tombstones
/// are applied.
/// <para/>
/// A batch is the only writer of the graph while it runs (<see cref="GraphWrites"/>): which use cases
/// hold a node is read at its start and decides at its end whether the node is deleted.
/// </remarks>
public class GraphChangesHandler(ILogger<GraphChangesHandler> logger, IGraphEventApplier applier, IDeletedUseCaseStore deletedUseCases)
{
    /// <summary>
    /// Handles <paramref name="batch"/> in order, until the end or the first message that fails.
    /// </summary>
    /// <param name="batch">The messages, in the order they were read.</param>
    /// <param name="readings">How the topic of each use case is read; a use case missing is read in generation 0.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>How many messages from the start are done, and the failure that stopped it, if any.</returns>
    public Task<BatchResult> Handle(
        IReadOnlyList<ConsumedMessage> batch, IReadOnlyDictionary<Guid, UseCaseReading> readings, CancellationToken cancellationToken) =>
        GraphWrites.Run(() => HandleAlone(batch, readings, cancellationToken), cancellationToken);

    private async Task<BatchResult> HandleAlone(
        IReadOnlyList<ConsumedMessage> batch, IReadOnlyDictionary<Guid, UseCaseReading> readings, CancellationToken cancellationToken)
    {
        var timer = Stopwatch.StartNew();
        var messages = batch.Select(message => Read(message, readings)).ToList();
        await PassOverStatesOfDeletedUseCases(messages, cancellationToken);
        var readable = messages.Where(message => message is not null).Select(message => message!).ToList();
        var read = timer.Elapsed;

        await applier.Prepare(readable, cancellationToken);
        var prepared = timer.Elapsed;

        var (handled, failure) = await ApplyAll(messages, flushEach: false, cancellationToken);
        var applied = timer.Elapsed;
        failure ??= await TryFlush(cancellationToken);

        if (failure is null)
            LogBatch(readable, timer.Elapsed, read, prepared - read, applied - prepared, timer.Elapsed - applied);

        if (failure is not null)
        {
            logger.LogWarning(failure, "Writing a batch of {Count} message(s) at once failed, applying them one by one.", batch.Count);

            applier.Discard();
            await applier.Prepare(readable, cancellationToken);
            (handled, failure) = await ApplyAll(messages, flushEach: true, cancellationToken);
        }

        return new BatchResult(handled, failure);
    }

    /// <summary>
    /// Applies the messages from the start until one fails. With <paramref name="flushEach"/> each
    /// one is written before the next, otherwise the caller flushes.
    /// </summary>
    private async Task<(int Handled, Exception? Failure)> ApplyAll(
        List<GraphStateMessage?> messages, bool flushEach, CancellationToken cancellationToken)
    {
        for (var i = 0; i < messages.Count; i++)
        {
            if (messages[i] is not { } message)
                continue;

            try
            {
                var outcome = await applier.Apply(message, cancellationToken);
                if (flushEach)
                    await applier.Flush(cancellationToken);

                if (outcome.Status == GraphEventStatus.Rejected)
                    logger.LogWarning("Passed over {Key} of use case {UseCase}: {Reason}", message.Key, message.UseCase, outcome.Reason);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                return (i, exception);
            }
        }

        return (messages.Count, null);
    }

    /// <summary>Where a batch spent its time, like the event router logs its batches.</summary>
    private void LogBatch(
        IReadOnlyList<GraphStateMessage> messages, TimeSpan total, TimeSpan read, TimeSpan prepare, TimeSpan apply, TimeSpan flush)
    {
        if (!logger.IsEnabled(LogLevel.Information))
            return;

        int nodes = 0, relations = 0, tombstones = 0;
        foreach (var message in messages)
        {
            if (message.State is null)
                tombstones++;
            else if (message.Key.Kind == GraphKeys.NodeKind)
                nodes++;
            else if (message.Key.Kind == GraphKeys.RelationKind)
                relations++;
        }

        var writes = applier.FlushTimings ?? new FlushTimings();
        var prepared = applier.PrepareTimings ?? new PrepareTimings();
        logger.LogInformation(
            "Processed {Count} state messages in {Elapsed} ms: {Nodes} nodes, {Relations} relations, {Tombstones} tombstones; " +
            "read {Read} ms, prepare {Prepare} ms (metadata {PrepareMetadata} ms, memberships {PrepareMemberships} ms, " +
            "relation memberships {PrepareRelationMemberships} ms, parks {PrepareParks} ms), apply {Apply} ms, flush {Flush} ms in {Flushes} flush(es): " +
            "PostgreSQL {Postgres} ms, ArcadeDB {Deleted} deletions {Deletions} ms, {Vertices} vertices {VertexMs} ms, {Edges} edges {EdgeMs} ms " +
            "(of these, looking up vertices {LookupMs} ms, reading edges {EdgeReadMs} ms).",
            messages.Count, Ms(total), nodes, relations, tombstones,
            Ms(read), Ms(prepare), Ms(prepared.Metadata), Ms(prepared.Memberships), Ms(prepared.RelationMemberships), Ms(prepared.Parks),
            Ms(apply), Ms(flush), writes.Flushes,
            Ms(writes.Postgres), writes.DeleteCount, Ms(writes.Deletions), writes.VertexCount, Ms(writes.Vertices), writes.EdgeCount, Ms(writes.Edges),
            Ms(writes.Lookups), Ms(writes.EdgeReads));
    }

    private static long Ms(TimeSpan span) => (long)span.TotalMilliseconds;

    /// <summary>Passes over the states, not the tombstones, on the topics of deleted use cases.</summary>
    private async Task PassOverStatesOfDeletedUseCases(List<GraphStateMessage?> messages, CancellationToken cancellationToken)
    {
        var deleted = await deletedUseCases.Deleted(cancellationToken);
        if (deleted.Count == 0)
            return;

        var passed = 0;
        for (var i = 0; i < messages.Count; i++)
        {
            if (messages[i] is { State: not null } message && deleted.Contains(message.UseCase))
            {
                messages[i] = null;
                passed++;
            }
        }

        if (passed > 0)
            logger.LogInformation("Passed over {Count} state message(s) of deleted use cases.", passed);
    }

    private async Task<Exception?> TryFlush(CancellationToken cancellationToken)
    {
        try
        {
            await applier.Flush(cancellationToken);
            return null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return exception;
        }
    }

    /// <summary>The log message of a skipped message.</summary>
    public const string SkipMessage = "Skipping {TopicPartitionOffset} ({EventType}, key {Key}): {Reason}";

    /// <summary>
    /// The message as the applier takes it, or <c>null</c> (logged) when it is passed over; never throws.
    /// </summary>
    /// <remarks>
    /// Read with <see cref="GraphJson.ReadState(string?, string?, byte[])"/>: the key is the identity, an
    /// id missing from the body comes from the key, and a body that names another key, does not fit the
    /// kind of its key or cannot be read is skipped with an error. A message without a body is a
    /// tombstone whatever its event type says. An event type of a newer contract version is skipped
    /// with a debug log.
    /// </remarks>
    private GraphStateMessage? Read(ConsumedMessage message, IReadOnlyDictionary<Guid, UseCaseReading> readings)
    {
        var eventType = GraphHeaders.TypeOf(message.Headers);
        StateEvent? read;
        try
        {
            read = GraphJson.ReadState(message.Key, eventType, message.Value);
        }
        catch (Exception exception)
        {
            logger.LogError(SkipMessage, Position(message), eventType ?? "no ce_type", message.Key, exception.Message);
            return null;
        }

        if (read is null || !GraphKeys.TryParse(message.Key, out var key))
        {
            logger.LogDebug(SkipMessage, Position(message), eventType ?? "no ce_type", message.Key, "not a type of this contract version");
            return null;
        }

        var useCase = GraphTopics.TryParseCurrent(message.Topic, out var topicUseCase) ? topicUseCase : Guid.Empty;
        var time = GraphHeaders.TimeOf(message.Headers);
        var (generation, rebuilding) = readings.GetValueOrDefault(useCase) ?? new UseCaseReading(0, false);

        // The applier takes a tombstone as a message without a state.
        var state = read is NodeStateDeleted or RelationStateDeleted or BatchAppliedDeleted ? null : read;
        return new GraphStateMessage(key, useCase, state, time, generation, rebuilding);
    }

    private static string Position(ConsumedMessage message) => $"{message.Topic} [{message.Partition}] @{message.Offset}";
}
