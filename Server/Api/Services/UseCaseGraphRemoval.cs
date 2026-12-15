// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Api.Utilities.Interfaces;
using Gaeco.Instance.Domain.Repositories;
using Gaeco.Instance.Infrastructure.Repositories;

namespace Gaeco.Instance.Api.Services;

/// <summary>How much <see cref="UseCaseGraphRemoval.TakeOutAsync"/> took out of a use case.</summary>
/// <param name="Instances">The instances the use case no longer holds.</param>
/// <param name="Deleted">Of these, the instances no other use case held, deleted with their edges.</param>
/// <param name="Relations">The relations the use case no longer holds.</param>
public sealed record UseCaseTakenOut(int Instances, int Deleted, int Relations);

/// <summary>
/// Takes a use case out of the graph: it lets go of its nodes and relations, <see cref="BatchSize"/>
/// at a time, and those no other use case holds are deleted: a node with its edges, an edge between
/// nodes that stay. For a deleted use case, and at the end of a rebuild of its state topic for what
/// the topic no longer holds (a lower generation).
/// </summary>
/// <remarks>
/// In steps, each in its own scope and as the only writer of the graph (<see cref="GraphWrites"/>),
/// so that a use case of tens of thousands of instances neither holds a transaction nor the memory of
/// all of them, and imports and edits of other use cases go on in between. Taking out what is gone
/// already is harmless.
/// </remarks>
public sealed class UseCaseGraphRemoval(IServiceScopeFactory scopes, IGraphChangeNotifier graphChangeNotifier, ILogger<UseCaseGraphRemoval> logger)
{
    /// <summary>How many instances one step takes out.</summary>
    public const int BatchSize = 500;

    /// <summary>How many relations one step takes out.</summary>
    public const int RelationBatchSize = 2000;

    /// <summary>
    /// Takes what the use case holds out of the graph, all of it or what it holds in a generation
    /// below <paramref name="below"/>, and tells its clients after each step that took something out,
    /// unless <paramref name="notify"/> is false.
    /// </summary>
    public async Task<UseCaseTakenOut> TakeOutAsync(Guid useCaseId, long? below, CancellationToken ct, bool notify = true)
    {
        int removed = 0, deleted = 0;
        while (true)
        {
            using var scope = scopes.CreateScope();
            var instances = scope.ServiceProvider.GetRequiredService<IInstanceRepository>();
            var graphEvents = scope.ServiceProvider.GetRequiredService<IGraphEventStore>();

            var step = await GraphWrites.Run(async () =>
            {
                var removal = await instances.DeleteInstancesOfUseCase(useCaseId, below, BatchSize, ct);

                // An edge waiting for a node that has just been deleted will never be drawn.
                if (removal.Deleted.Count > 0)
                    await graphEvents.ReleaseTouching(removal.Deleted, ct);
                return removal;
            }, ct);

            if (step.Removed.Count == 0)
                break;

            if (notify)
                graphChangeNotifier.NotifyChanged(useCaseId);
            removed += step.Removed.Count;
            deleted += step.Deleted.Count;
            logger.LogDebug("Took {Count} instances out of use case {UseCaseId}, {Total} so far.", step.Removed.Count, useCaseId, removed);
        }

        var relations = 0;
        while (true)
        {
            using var scope = scopes.CreateScope();
            var instances = scope.ServiceProvider.GetRequiredService<IInstanceRepository>();
            var graphEvents = scope.ServiceProvider.GetRequiredService<IGraphEventStore>();

            var step = await GraphWrites.Run(async () =>
            {
                var removal = await instances.DeleteRelationsOfUseCase(useCaseId, below, RelationBatchSize, ct);

                // A relation no use case holds is not drawn later from its park.
                if (removal.Deleted.Count > 0)
                    await graphEvents.Release(removal.Deleted, ct);
                return removal;
            }, ct);

            if (step.Removed == 0)
                break;

            if (notify)
                graphChangeNotifier.NotifyChanged(useCaseId);
            relations += step.Removed;
        }

        return new UseCaseTakenOut(removed, deleted, relations);
    }
}
