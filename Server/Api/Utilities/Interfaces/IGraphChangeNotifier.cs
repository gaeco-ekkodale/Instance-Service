// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.Instance.Api.Utilities.Interfaces;

/// <summary>
/// Announces that the instances of a use case changed, so that the clients looking at it
/// refetch them.
/// </summary>
/// <remarks>
/// Neither method blocks or sends anything itself, so a failing notification can never fail the
/// write that caused it. The empty use case ID (<see cref="Guid.Empty"/>) is ignored.
/// </remarks>
public interface IGraphChangeNotifier
{
    /// <summary>
    /// Queues a notification for one use case without saying which nodes changed: its clients read
    /// the whole graph again.
    /// </summary>
    /// <param name="useCaseId">The ID of the use case whose instances changed.</param>
    void NotifyChanged(Guid useCaseId);

    /// <summary>
    /// Queues a notification for one use case naming the nodes that changed: its clients read only
    /// those again.
    /// </summary>
    /// <param name="useCaseId">The ID of the use case whose instances changed.</param>
    /// <param name="upserted">The nodes written, and both ends of every relation written or deleted.</param>
    /// <param name="deleted">The nodes deleted.</param>
    /// <param name="causedBy">
    /// The event ID or batch ID of the change that caused it, if known, so the browser that made the
    /// change sees it has arrived.
    /// </param>
    void NotifyChanged(Guid useCaseId, IReadOnlyCollection<string> upserted, IReadOnlyCollection<string> deleted, string? causedBy = null);

    /// <summary>
    /// Queues one notification for the changes of many messages, e.g. of a batch of the state topic.
    /// </summary>
    /// <param name="useCaseId">The ID of the use case whose instances changed.</param>
    /// <param name="upserted">The nodes written, and both ends of every relation written or deleted.</param>
    /// <param name="deleted">The nodes deleted.</param>
    /// <param name="causedBy">The event IDs and batch IDs of the changes that caused it.</param>
    void NotifyChanged(Guid useCaseId, IReadOnlyCollection<string> upserted, IReadOnlyCollection<string> deleted, IReadOnlyCollection<string> causedBy);
}
