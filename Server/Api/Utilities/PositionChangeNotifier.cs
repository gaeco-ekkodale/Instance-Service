// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Api.Hubs;
using System.Threading.Channels;

namespace Gaeco.Instance.Api.Utilities;

/// <summary>Places on a board queued for the clients of its use case.</summary>
/// <param name="UseCaseId">The use case.</param>
/// <param name="Change">What was placed.</param>
public sealed record PositionChange(Guid UseCaseId, PositionsChanged Change);

/// <summary>
/// Announces places saved on a board to the clients of its use case. Queues only, so that a failing
/// announcement never fails the save.
/// </summary>
public interface IPositionChangeNotifier
{
    /// <summary>Queues the announcement of one save.</summary>
    void Notify(Guid useCaseId, PositionsChanged change);
}

/// <summary>
/// In-memory queue of the saves to announce, drained by <see cref="Services.PositionBroadcastWorker"/>.
/// Registered as a singleton.
/// </summary>
/// <remarks>
/// Unlike graph changes, saves are announced one by one and at once: a client applies a save only
/// when it holds the one before, and reads what it missed when it does not.
/// </remarks>
public class PositionChangeNotifier : IPositionChangeNotifier
{
    private readonly Channel<PositionChange> _queue = Channel.CreateUnbounded<PositionChange>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });

    /// <summary>The reader side of the queue, consumed by the background worker.</summary>
    public ChannelReader<PositionChange> Reader => _queue.Reader;

    /// <inheritdoc />
    public void Notify(Guid useCaseId, PositionsChanged change) =>
        _queue.Writer.TryWrite(new PositionChange(useCaseId, change));
}
