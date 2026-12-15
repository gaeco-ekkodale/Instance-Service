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
using Gaeco.Instance.Api.Utilities.Interfaces;
using System.Threading.Channels;

namespace Gaeco.Instance.Api.Utilities;

/// <summary>
/// A change queued for the clients of a use case.
/// </summary>
/// <param name="UseCaseId">The use case.</param>
/// <param name="Nodes">The nodes it touched, or <c>null</c> when they are not known.</param>
/// <param name="CausedBy">The event IDs or batch IDs that caused it, if known.</param>
public sealed record GraphChange(Guid UseCaseId, GraphChanges? Nodes, IReadOnlyCollection<string>? CausedBy = null);

/// <summary>
/// Unbounded in-memory queue of the changes whose clients are waiting to be notified.
/// Registered as a singleton, drained by <see cref="Services.GraphChangeBroadcastWorker"/>.
/// </summary>
/// <remarks>
/// Queued notifications only live in memory. A restart drops them, which costs the connected
/// clients one refresh - they refetch on their next change or when the tab is focused again.
/// </remarks>
public class GraphChangeNotifier : IGraphChangeNotifier
{
    private readonly Channel<GraphChange> _queue = Channel.CreateUnbounded<GraphChange>(
        new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false
        });

    /// <summary>
    /// The reader side of the queue, consumed by the background worker.
    /// </summary>
    public ChannelReader<GraphChange> Reader => _queue.Reader;

    /// <inheritdoc />
    public void NotifyChanged(Guid useCaseId)
    {
        if (useCaseId == Guid.Empty)
            return;

        _queue.Writer.TryWrite(new GraphChange(useCaseId, null));
    }

    /// <inheritdoc />
    public void NotifyChanged(Guid useCaseId, IReadOnlyCollection<string> upserted, IReadOnlyCollection<string> deleted, string? causedBy = null) =>
        NotifyChanged(useCaseId, upserted, deleted, string.IsNullOrEmpty(causedBy) ? Array.Empty<string>() : new[] { causedBy });

    /// <inheritdoc />
    public void NotifyChanged(Guid useCaseId, IReadOnlyCollection<string> upserted, IReadOnlyCollection<string> deleted, IReadOnlyCollection<string> causedBy)
    {
        if (useCaseId == Guid.Empty)
            return;

        // A change too large to be announced by ID is not queued by ID either.
        _queue.Writer.TryWrite(upserted.Count + deleted.Count > GraphHub.MaxAnnouncedIds
            ? new GraphChange(useCaseId, null, causedBy)
            : new GraphChange(useCaseId, new GraphChanges([.. upserted], [.. deleted]), causedBy));
    }
}
