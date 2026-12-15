// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Domain.Repositories;

namespace Gaeco.Instance.Api.Services;

/// <summary>
/// Takes a deleted use case out of the graph (<see cref="UseCaseGraphRemoval"/>), then the places on
/// its boards, and marks it cleaned up. Announcing is the event router's: it sends the tombstones of
/// the use case on its state topic; this also removes what the topic never deleted.
/// </summary>
/// <remarks>
/// Called by <see cref="Messaging.Consumers.GraphChangesConsumer"/> once it no longer reads the use
/// case's state topic, so nothing it reads brings the use case back meanwhile. A use case is marked
/// as cleaned up only once nothing of it is left, so the removal goes on after a restart; taking out
/// what is gone already is harmless.
/// </remarks>
public sealed class UseCaseCleanup(IServiceScopeFactory scopes, UseCaseGraphRemoval removal, ILogger<UseCaseCleanup> logger)
{
    /// <summary>Takes the use case out of the graph and off its boards, and marks it cleaned up.</summary>
    public async Task CleanUpAsync(Guid useCaseId, CancellationToken ct)
    {
        var removed = await removal.TakeOutAsync(useCaseId, below: null, ct);

        using (var scope = scopes.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<INodePositionStore>().DeleteUseCase(useCaseId, ct);
            await scope.ServiceProvider.GetRequiredService<IDeletedUseCaseStore>().MarkCleaned(useCaseId, ct);
        }

        logger.LogInformation(
            "Took {InstanceCount} instances and {RelationCount} relations out of deleted use case {UseCaseId}; {DeletedCount} instances no other use case held were deleted.",
            removed.Instances, removed.Relations, useCaseId, removed.Deleted);
    }
}
