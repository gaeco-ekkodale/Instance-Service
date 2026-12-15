// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Domain.Models.Messaging;

namespace Gaeco.Instance.Domain.Repositories;

/// <summary>Another reader wrote the checkpoint since this one read it.</summary>
public sealed class CheckpointConflictException(string topic)
    : Exception($"Another reader moved the read position of {topic}; one reader per database.");

/// <summary>
/// The read positions of the state topic reader, one row per topic and partition, stored next to the
/// data they produced.
/// </summary>
/// <remarks>
/// Every write is conditional on the position, generation and rebuild mark the reader last saw, so two
/// readers on one database can never both move a position: the second one fails with
/// <see cref="CheckpointConflictException"/> and starts over.
/// </remarks>
public interface IConsumerCheckpointStore
{
    /// <summary>The checkpoint of partition 0 of a topic, or <c>null</c> if it has never been read.</summary>
    Task<ConsumerCheckpoint?> Load(string topic, CancellationToken cancellationToken = default);

    /// <summary>Every stored checkpoint of partition 0, ordered by topic.</summary>
    Task<IReadOnlyList<ConsumerCheckpoint>> LoadAll(CancellationToken cancellationToken = default);

    /// <summary>
    /// Starts a rebuild of a topic at <paramref name="from"/> in <paramref name="generation"/>, adding
    /// the checkpoint if <paramref name="seen"/> is null.
    /// </summary>
    /// <param name="topic">The topic.</param>
    /// <param name="topicId">The topic id, or null for a broker without topic ids.</param>
    /// <param name="from">The first offset of the partition.</param>
    /// <param name="generation">The generation of the rebuild, above any the topic's use case holds.</param>
    /// <param name="seen">The checkpoint as the reader read it, or null if there was none.</param>
    /// <param name="consumerGroup">The reader's consumer group, for information.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <exception cref="CheckpointConflictException">The checkpoint is no longer <paramref name="seen"/>.</exception>
    Task StartRebuild(
        string topic, string? topicId, long from, long generation, ConsumerCheckpoint? seen, string consumerGroup, CancellationToken cancellationToken = default);

    /// <summary>Moves the read position from <paramref name="from"/> to <paramref name="next"/>, and ends a rebuild if asked.</summary>
    /// <exception cref="CheckpointConflictException">
    /// The checkpoint is no longer at <paramref name="from"/> in <paramref name="generation"/> with the rebuild mark <paramref name="rebuilding"/>.
    /// </exception>
    Task Move(
        string topic, long from, long generation, bool rebuilding, long next, bool endRebuild, string consumerGroup, CancellationToken cancellationToken = default);

    /// <summary>Deletes the checkpoint of a topic whose use case was taken out of the graph.</summary>
    /// <exception cref="CheckpointConflictException">The checkpoint is no longer at <paramref name="from"/> in <paramref name="generation"/>.</exception>
    Task Delete(string topic, long from, long generation, CancellationToken cancellationToken = default);
}
