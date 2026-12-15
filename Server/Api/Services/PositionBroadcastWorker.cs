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
/// Sends the queued saves of places to the clients of their use case, in the order they were saved.
/// A failed send is logged and dropped: the clients notice the gap in the sequence with the next one.
/// </summary>
public class PositionBroadcastWorker(
    PositionChangeNotifier notifier,
    IHubContext<GraphHub> hub,
    ILogger<PositionBroadcastWorker> logger) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var (useCaseId, change) in notifier.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    await hub.Clients
                        .Group(GraphHub.GroupFor(useCaseId))
                        .SendAsync(GraphHub.PositionsChangedEvent, useCaseId, change, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Failed to announce places on board {Board} of use case {UseCaseId}", change.Board, useCaseId);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown.
        }
    }
}
