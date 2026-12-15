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

namespace Gaeco.Instance.Api.Messaging;

/// <summary>
/// One consumed message, with its headers decoded as UTF-8.
/// </summary>
/// <param name="Topic">The topic it was read from.</param>
/// <param name="Partition">The partition it was read from.</param>
/// <param name="Offset">Its offset in the partition.</param>
/// <param name="Value">The body as UTF-8, <c>null</c> for a message without one (a tombstone).</param>
/// <param name="Headers">The headers; empty if there are none.</param>
/// <param name="Key">The key, <c>null</c> for a message without one.</param>
public sealed record ConsumedMessage(
    string Topic,
    int Partition,
    long Offset,
    byte[]? Value,
    IReadOnlyDictionary<string, string> Headers,
    string? Key = null);

/// <summary>
/// What became of a batch.
/// </summary>
/// <param name="Handled">
/// How many messages, counted from the start of the batch, are done: applied, published and
/// recorded. The read position moves past exactly these.
/// </param>
/// <param name="Failure">
/// Why the message after the handled ones could not be handled, or <c>null</c> when the whole batch
/// is done.
/// </param>
public sealed record BatchResult(int Handled, Exception? Failure = null);

/// <summary>How a use case's state topic is read.</summary>
/// <param name="Generation">The generation of the read, see <see cref="Domain.Models.Messaging.ConsumerCheckpoint.Generation"/>.</param>
/// <param name="Rebuilding">True while the topic is read again from its start.</param>
public sealed record UseCaseReading(long Generation, bool Rebuilding);

/// <summary>
/// Where the read position goes after a batch. Kept apart from the consumer so it can be tested
/// without a broker.
/// </summary>
public static class BatchProgress
{
    /// <summary>
    /// The next offset to read, per partition, once the first <paramref name="handled"/> messages
    /// of the batch are done.
    /// </summary>
    public static IReadOnlyList<(string Topic, int Partition, long NextOffset)> Checkpoints(
        IReadOnlyList<ConsumedMessage> batch, int handled) =>
        batch.Take(handled)
            .GroupBy(message => (message.Topic, message.Partition))
            .Select(group => (group.Key.Topic, group.Key.Partition, group.Max(message => message.Offset) + 1))
            .ToList();
}

/// <summary>
/// The use cases whose rebuild changed the graph. While a topic is rebuilt its clients are not told of
/// each batch; the end of the rebuild tells them once, if anything changed. Singleton.
/// </summary>
public sealed class RebuildChanges
{
    private readonly ConcurrentDictionary<Guid, byte> _changed = new();

    /// <summary>Records that the rebuild of the use case changed the graph.</summary>
    public void Changed(Guid useCaseId) => _changed.TryAdd(useCaseId, 0);

    /// <summary>Whether the rebuild of the use case changed the graph; forgets it.</summary>
    public bool Take(Guid useCaseId) => _changed.TryRemove(useCaseId, out _);
}
