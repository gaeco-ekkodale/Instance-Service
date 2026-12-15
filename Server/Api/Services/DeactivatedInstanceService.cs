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

/// <summary>
/// What an admin sees of and does with the instances of deactivated classifications (see
/// <see cref="InstanceDeactivationHandler"/>).
/// </summary>
public interface IDeactivatedInstanceService
{
    /// <summary>The deactivated classifications with their number of instances, ordered by identifier.</summary>
    /// <param name="ct">Cancels the read.</param>
    Task<IReadOnlyList<DeactivatedClassificationSummary>> ListAsync(CancellationToken ct = default);

    /// <summary>Deletes the instances of one deactivated classification.</summary>
    /// <param name="classificationId">The classification identifier.</param>
    /// <param name="ct">Cancels the purge between two steps.</param>
    /// <returns>What was purged, or <c>null</c> when the classification is not deactivated.</returns>
    Task<PurgeResult?> PurgeAsync(string classificationId, CancellationToken ct = default);

    /// <summary>Deletes the instances of every deactivated classification.</summary>
    /// <param name="ct">Cancels the purge between two steps.</param>
    Task<PurgeResult> PurgeAllAsync(CancellationToken ct = default);
}

/// <summary>A deactivated classification.</summary>
/// <param name="ClassificationId">The classification identifier.</param>
/// <param name="Since">When the last guideline defining it let go of it.</param>
/// <param name="InstanceCount">How many instances it has.</param>
public sealed record DeactivatedClassificationSummary(string ClassificationId, DateTimeOffset Since, int InstanceCount);

/// <summary>What a purge deleted.</summary>
/// <param name="Classifications">The deactivated classifications purged.</param>
/// <param name="Instances">The instances deleted.</param>
public sealed record PurgeResult(int Classifications, int Instances);

/// <inheritdoc/>
/// <remarks>
/// A purge deletes like every other deletion of the instances of a classification: vertices with
/// their edges, metadata rows and the relations parked for them. It publishes nothing, as each
/// instance was announced as deleted when it was deactivated. The classification stays deactivated
/// until a guideline defines it again.
/// </remarks>
public class DeactivatedInstanceService(
    IInstanceRepository instances,
    IDeactivatedClassificationStore deactivated,
    IGraphEventStore graphEventStore,
    IGraphChangeNotifier graphChangeNotifier,
    ILogger<DeactivatedInstanceService> logger) : IDeactivatedInstanceService
{
    /// <inheritdoc/>
    public async Task<IReadOnlyList<DeactivatedClassificationSummary>> ListAsync(CancellationToken ct = default)
    {
        var classifications = await deactivated.List(ct);
        var counts = await instances.CountInstances(null, [.. classifications.Select(c => c.Identifier)], ct);

        return classifications
            .Select(c => new DeactivatedClassificationSummary(c.Identifier, c.Since, counts.GetValueOrDefault(c.Identifier)))
            .ToList();
    }

    /// <inheritdoc/>
    public async Task<PurgeResult?> PurgeAsync(string classificationId, CancellationToken ct = default)
    {
        if ((await deactivated.Deactivated([classificationId], ct)).Count == 0)
            return null;

        return await PurgeAsync([classificationId], ct);
    }

    /// <inheritdoc/>
    public async Task<PurgeResult> PurgeAllAsync(CancellationToken ct = default) =>
        await PurgeAsync([.. (await deactivated.List(ct)).Select(c => c.Identifier)], ct);

    private async Task<PurgeResult> PurgeAsync(IReadOnlyCollection<string> classificationIds, CancellationToken ct)
    {
        if (classificationIds.Count == 0)
            return new PurgeResult(0, 0);

        var deleted = await GraphWrites.Run(async () =>
        {
            var instancesDeleted = await instances.DeleteInstancesByClassificationIds(classificationIds);

            // An edge waiting for a node that has just been deleted will never be drawn.
            if (instancesDeleted.Count > 0)
                await graphEventStore.ReleaseTouching(instancesDeleted.Select(instance => instance.Id).Distinct(), ct);
            return instancesDeleted;
        }, ct);

        foreach (var useCaseId in deleted.Select(instance => instance.UseCaseId).OfType<Guid>().Distinct())
            graphChangeNotifier.NotifyChanged(useCaseId);

        var count = deleted.Select(instance => instance.Id).Distinct().Count();
        logger.LogInformation(
            "Purged {InstanceCount} instances of {ClassificationCount} deactivated classifications.",
            count, classificationIds.Count);

        return new PurgeResult(classificationIds.Count, count);
    }
}
