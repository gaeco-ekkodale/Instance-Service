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

/// <summary>
/// The outbox of the graph changes made through the REST API: written in the transaction of the
/// request, published to the inbox afterwards.
/// </summary>
public interface IGraphOutboxStore
{
    /// <summary>
    /// Adds a message to the outbox. Saved with the next <c>SaveChanges</c> of the context, so in the
    /// same transaction as whatever else the caller saves.
    /// </summary>
    void Add(OutboxMessage message);

    /// <summary>How many messages wait to be published.</summary>
    Task<long> CountPending(CancellationToken cancellationToken = default);

    /// <summary>Saves what was added.</summary>
    Task SaveAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Hands the oldest message to <paramref name="publish"/> and deletes it once that returned. If it
    /// throws, the message stays, with a new <see cref="OutboxMessage.BatchId"/> for the next attempt.
    /// </summary>
    /// <param name="publish">Publishes the message.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Whether a message was published, the outbox was empty, or another replica is publishing.</returns>
    Task<OutboxPublishResult> PublishNext(Func<OutboxMessage, CancellationToken, Task> publish, CancellationToken cancellationToken = default);
}

/// <summary>What <see cref="IGraphOutboxStore.PublishNext"/> did.</summary>
public enum OutboxPublishResult
{
    /// <summary>The oldest message was published and deleted.</summary>
    Published,

    /// <summary>The outbox was empty.</summary>
    Empty,

    /// <summary>
    /// Another replica held the publish lock: one replica at a time, as they share the producer's
    /// <c>transactional.id</c>. Whether the outbox is empty is not known.
    /// </summary>
    Busy,
}
