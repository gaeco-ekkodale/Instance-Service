// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.UseCase.Projection;
using Gaeco.Instance.Api.Messaging;
using Gaeco.Instance.Domain.Repositories;

namespace Gaeco.Instance.Api.Services;

/// <summary>
/// Use case projection hook: tells the state topic reader (<see cref="StateTopicUseCases"/>) which use
/// cases exist and which are deleted, and records a deleted use case until <see cref="UseCaseCleanup"/>
/// has taken it out.
/// </summary>
/// <remarks>
/// Only recorded here: the handler runs inside the transaction of the batch of use case events, and
/// deleting tens of thousands of instances there would hold it for minutes. The record commits with
/// the projection, so a deletion is never lost, and a redelivered event records it once.
/// </remarks>
public sealed class UseCaseCleanupHandler(
    IDeletedUseCaseStore deletedUseCases,
    StateTopicUseCases useCases,
    ILogger<UseCaseCleanupHandler> logger) : IUseCaseProjectionHandler
{
    /// <inheritdoc/>
    /// <remarks>A use case that exists again is no longer deleted.</remarks>
    public async Task OnBatchAppliedAsync(UseCaseChanges changes, CancellationToken cancellationToken)
    {
        foreach (var change in changes.UpsertedUseCases)
        {
            await deletedUseCases.Remove(change.UseCaseId, cancellationToken);
            useCases.Upserted(change.UseCaseId);
        }

        foreach (var change in changes.DeletedUseCases)
        {
            await deletedUseCases.Add(change.UseCaseId, cancellationToken);
            useCases.Deleted(change.UseCaseId);
            logger.LogInformation("Use case {UseCaseId} was deleted; its instances will be deleted.", change.UseCaseId);
        }
    }
}
