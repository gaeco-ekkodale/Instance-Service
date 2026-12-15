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
using Gaeco.Instance.Api.Utilities;
using Microsoft.AspNetCore.SignalR;

namespace Gaeco.Instance.Api.Services;

/// <summary>
/// Sends the queued graph change notifications, outside of the request and consume path.
/// </summary>
/// <remarks>
/// Queued changes are collected over a fixed window, so a use case is announced once per window
/// however many instances were written in it. This keeps a bulk import - which writes one
/// instance per Kafka message - from making every connected client refetch hundreds of times.
/// The announcement names the nodes changed in the window, the last change of each node winning,
/// unless one change of the window did not name them or more than
/// <see cref="GraphHub.MaxAnnouncedIds"/> changed. It also names the changes that caused them
/// (<c>CausedBy</c>), up to <see cref="GraphHub.MaxAnnouncedIds"/>.
/// </remarks>
public class GraphChangeBroadcastWorker : BackgroundService
{
    /// <summary>
    /// How long changes are collected before the clients of a use case are told once, and with
    /// that the worst case delay until the change of one user reaches the others.
    /// </summary>
    /// <remarks>
    /// A second is short enough to feel immediate next to the round trip that follows it, and
    /// long enough to fold a bulk import into a handful of announcements instead of one per
    /// written instance.
    /// </remarks>
    public static readonly TimeSpan BroadcastWindow = TimeSpan.FromSeconds(1);

    private readonly GraphChangeNotifier _notifier;
    private readonly IHubContext<GraphHub> _hub;
    private readonly ILogger<GraphChangeBroadcastWorker> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="GraphChangeBroadcastWorker"/> class.
    /// </summary>
    /// <param name="notifier">The queue to drain.</param>
    /// <param name="hub">The hub used to reach the clients of a use case.</param>
    /// <param name="logger">The logger.</param>
    public GraphChangeBroadcastWorker(
        GraphChangeNotifier notifier,
        IHubContext<GraphHub> hub,
        ILogger<GraphChangeBroadcastWorker> logger)
    {
        _notifier = notifier;
        _hub = hub;
        _logger = logger;
    }

    /// <summary>
    /// Reads queued use case IDs and notifies their clients until shutdown.
    /// </summary>
    /// <param name="stoppingToken">Cancellation token signalled on shutdown.</param>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "Graph change broadcast worker started, collecting changes for {WindowMs}ms",
            BroadcastWindow.TotalMilliseconds);

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var first = await _notifier.Reader.ReadAsync(stoppingToken);
                var changes = await CollectWindowAsync(first, stoppingToken);

                await BroadcastAsync(changes, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown.
        }

        _logger.LogInformation("Graph change broadcast worker stopped");
    }

    /// <summary>
    /// Collects the changes queued within one window of the first one, per use case.
    /// </summary>
    /// <remarks>
    /// A fixed window rather than a delay that restarts on every change: a use case written to
    /// continuously would otherwise keep postponing its own notification.
    /// </remarks>
    /// <param name="first">The change that opened the window.</param>
    /// <param name="stoppingToken">Cancellation token signalled on shutdown.</param>
    /// <returns>The changed nodes per use case to announce.</returns>
    private async Task<Dictionary<Guid, ChangedNodes>> CollectWindowAsync(GraphChange first, CancellationToken stoppingToken)
    {
        var changes = new Dictionary<Guid, ChangedNodes>();

        await Task.Delay(BroadcastWindow, stoppingToken);

        for (var change = first; change is not null; change = _notifier.Reader.TryRead(out var next) ? next : null)
        {
            if (!changes.TryGetValue(change.UseCaseId, out var nodes))
                changes[change.UseCaseId] = nodes = new ChangedNodes();
            nodes.Add(change.Nodes, change.CausedBy);
        }

        return changes;
    }

    /// <summary>
    /// Notifies the clients of every collected use case. A failed notification is logged and
    /// dropped: it costs those clients one refresh, and the next change announces the use case
    /// again.
    /// </summary>
    /// <param name="changes">The changed nodes per use case to announce.</param>
    /// <param name="stoppingToken">Cancellation token signalled on shutdown.</param>
    private async Task BroadcastAsync(Dictionary<Guid, ChangedNodes> changes, CancellationToken stoppingToken)
    {
        foreach (var (useCaseId, nodes) in changes)
        {
            if (stoppingToken.IsCancellationRequested)
                return;

            try
            {
                await _hub.Clients
                    .Group(GraphHub.GroupFor(useCaseId))
                    .SendAsync(GraphHub.GraphChangedEvent, useCaseId, nodes.ToAnnouncement(), nodes.CausedBy, stoppingToken);

                _logger.LogDebug("Announced changes of use case {UseCaseId}", useCaseId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to announce changes of use case {UseCaseId}", useCaseId);
            }
        }
    }

    /// <summary>
    /// The nodes of one use case changed within a window, each with its last change, until a change
    /// without nodes or more than <see cref="GraphHub.MaxAnnouncedIds"/> of them make them unknown.
    /// </summary>
    private sealed class ChangedNodes
    {
        private Dictionary<string, bool>? _deletedById = new(StringComparer.Ordinal);
        private readonly HashSet<string> _causedBy = new(StringComparer.Ordinal);

        /// <summary>The event IDs and batch IDs that caused the changes, in no particular order.</summary>
        public IReadOnlyList<string> CausedBy => [.. _causedBy];

        public void Add(GraphChanges? nodes, IReadOnlyCollection<string>? causedBy)
        {
            foreach (var cause in causedBy ?? [])
            {
                if (!string.IsNullOrEmpty(cause) && _causedBy.Count < GraphHub.MaxAnnouncedIds)
                    _causedBy.Add(cause);
            }

            if (_deletedById is null)
                return;

            if (nodes is null)
            {
                _deletedById = null;
                return;
            }

            foreach (var id in nodes.Upserted)
                _deletedById[id] = false;
            foreach (var id in nodes.Deleted)
                _deletedById[id] = true;

            if (_deletedById.Count > GraphHub.MaxAnnouncedIds)
                _deletedById = null;
        }

        /// <summary>The nodes to announce, or <c>null</c> when the whole graph is to be read again.</summary>
        public GraphChanges? ToAnnouncement() => _deletedById is null
            ? null
            : new GraphChanges(
                [.. _deletedById.Where(entry => !entry.Value).Select(entry => entry.Key)],
                [.. _deletedById.Where(entry => entry.Value).Select(entry => entry.Key)]);
    }
}
