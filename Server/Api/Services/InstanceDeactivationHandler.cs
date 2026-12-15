// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Guideline.Projection;
using Gaeco.Instance.Api.Utilities.Interfaces;
using Gaeco.Instance.Domain.Repositories;

namespace Gaeco.Instance.Api.Services;

/// <summary>
/// Guideline projection hook: deactivates the instances of a classification that no guideline
/// defines any more, and reactivates them once a guideline defines it again.
/// </summary>
/// <remarks>
/// <para>
/// The mark hides the instances from the API (no rights apply to their classification). Announcing
/// is the event router's: it withdraws the nodes on the state topics, which deletes them here as
/// well, and announces them again with their values and relations once a guideline defines the
/// classification again.
/// </para>
/// <para>
/// Instances name their classification by identifier only, so they stay active while any guideline
/// defines that identifier. Whether one does is a question across keys: a batch may hold part of a
/// publication (a poll can cut a Kafka transaction, e.g. a classification deleted in one guideline and
/// added in another), so the hook answers it only once the projection is caught up
/// (<see cref="OnCaughtUpAsync"/>), against the projection: every classification that instances or
/// rights name and no guideline defines is marked, every mark of a classification a guideline defines
/// is removed. The marks commit with the transaction of the catch-up.
/// </para>
/// </remarks>
public sealed class InstanceDeactivationHandler(
    IInstanceRepository instances,
    IDeactivatedClassificationStore deactivated,
    IGraphChangeNotifier graphChangeNotifier,
    ILogger<InstanceDeactivationHandler> logger) : IGuidelineProjectionHandler
{
    /// <inheritdoc/>
    /// <remarks>Nothing per batch: a batch may hold part of a publication.</remarks>
    public Task OnBatchAppliedAsync(GuidelineChanges changes, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc/>
    public async Task OnCaughtUpAsync(string topic, CancellationToken cancellationToken)
    {
        var reactivated = await deactivated.ReactivateDefined(cancellationToken);
        if (reactivated.Count > 0)
        {
            var useCases = await NotifyAsync(reactivated, cancellationToken);
            logger.LogInformation(
                "Reactivated the instances of {ClassificationCount} classifications a guideline defines again ({Classifications}), in {UseCaseCount} use cases.",
                reactivated.Count, Sample(reactivated), useCases);
        }

        var marked = await deactivated.DeactivateUndefined(cancellationToken);
        if (marked.Count > 0)
        {
            var useCases = await NotifyAsync(marked, cancellationToken);
            logger.LogInformation(
                "Deactivated the instances of {ClassificationCount} classifications no guideline defines ({Classifications}), in {UseCaseCount} use cases.",
                marked.Count, Sample(marked), useCases);
        }
    }

    /// <summary>Tells the clients of every use case holding instances of the classifications; returns how many.</summary>
    private async Task<int> NotifyAsync(IReadOnlyCollection<string> classificationIds, CancellationToken cancellationToken)
    {
        var useCases = await instances.UseCasesHolding(classificationIds, cancellationToken);
        foreach (var useCase in useCases)
            graphChangeNotifier.NotifyChanged(useCase);
        return useCases.Count;
    }

    /// <summary>Up to ten identifiers for the log.</summary>
    private static string Sample(IReadOnlyList<string> identifiers) =>
        identifiers.Count <= 10 ? string.Join(", ", identifiers) : $"{string.Join(", ", identifiers.Take(10))} …";
}
