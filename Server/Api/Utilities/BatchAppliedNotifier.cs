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
using Gaeco.Instance.Api.Hubs;
using Gaeco.Instance.Api.Options;
using Gaeco.Instance.Api.Utilities.Interfaces;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;

namespace Gaeco.Instance.Api.Utilities;

/// <summary>
/// <see cref="IBatchAppliedNotifier"/> over the graph hub (<see cref="GraphHub.BatchAppliedEvent"/>).
/// </summary>
/// <remarks>
/// The clients refetch through <see cref="GraphHub.GraphChangedEvent"/> anyway; this only lets them
/// say that an import arrived. A failed send costs that message and nothing else.
/// </remarks>
public class BatchAppliedNotifier(IHubContext<GraphHub> hub, IOptions<KafkaOptions> kafka, ILogger<BatchAppliedNotifier> logger) : IBatchAppliedNotifier
{
    /// <summary>A batch applied longer ago than this is read on a replay and not announced.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(10);

    /// <inheritdoc />
    public void NotifyApplied(Guid useCaseId, BatchApplied batch, DateTimeOffset? appliedAt)
    {
        if (useCaseId == Guid.Empty || batch.App == kafka.Value.Module || appliedAt is null || DateTimeOffset.UtcNow - appliedAt > MaxAge)
            return;

        _ = SendAsync(useCaseId, batch);
    }

    private async Task SendAsync(Guid useCaseId, BatchApplied batch)
    {
        try
        {
            await hub.Clients.Group(GraphHub.GroupFor(useCaseId)).SendAsync(GraphHub.BatchAppliedEvent, useCaseId, batch);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not announce batch {BatchId} of use case {UseCaseId}.", batch.BatchId, useCaseId);
        }
    }
}
