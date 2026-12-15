// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Api.Dto;
using Gaeco.Instance.Api.Utilities.Provider;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Enums;
using Gaeco.Instance.Domain.Models.Navigation;
using Gaeco.Instance.Domain.Repositories;
using Gaeco.Instance.Infrastructure.Exceptions;

namespace Gaeco.Instance.Api.Services;

/// <summary>
/// What the navigation view reads: lists of elements and the counts of the relation tabs, always
/// limited to the active elements the use case holds and to what the caller may read in it.
/// </summary>
public interface INavigationService
{
    /// <summary>
    /// One page of a list. Only elements of classifications the caller may read are listed, and
    /// only properties the caller may read are returned, searched, filtered, sorted and counted.
    /// </summary>
    /// <exception cref="NotFoundException">The use case does not hold the element whose neighbours are listed.</exception>
    /// <exception cref="UnauthorizedAccessException">The caller may not read the element whose neighbours are listed.</exception>
    /// <exception cref="ArgumentException">Neither an element with a relation nor classifications are given, or a filter value is invalid.</exception>
    Task<BrowseResult> BrowseAsync(Guid useCaseId, BrowseQuery query, string token, CancellationToken ct = default);

    /// <summary>
    /// How many elements the caller may read are related to an element, per relation, direction
    /// and classification of the other end.
    /// </summary>
    /// <exception cref="NotFoundException">The use case does not hold the element.</exception>
    /// <exception cref="UnauthorizedAccessException">The caller may not read the element.</exception>
    Task<IReadOnlyList<RelationCountResult>> CountRelationsAsync(Guid useCaseId, string instanceId, string token, CancellationToken ct = default);

    /// <summary>
    /// The classifications the caller may read in the use case with name, guideline and the number of
    /// their active elements, for the start page. A readable classification without elements counts 0.
    /// </summary>
    Task<IReadOnlyList<ClassificationCount>> CountClassificationsAsync(Guid useCaseId, string token, CancellationToken ct = default);
}

/// <inheritdoc/>
public class NavigationService(
    INavigationRepository navigation,
    IInstanceRepository instances,
    IAccessRightsProvider accessRightsProvider,
    IUserGroupProvider userGroupProvider,
    IOntologyProvider ontology,
    IGuidelineReconstructionService reconstruction) : INavigationService
{
    /// <inheritdoc/>
    public async Task<BrowseResult> BrowseAsync(Guid useCaseId, BrowseQuery query, string token, CancellationToken ct = default)
    {
        var groupIds = await userGroupProvider.GetUserGroupIdsAsync(token, ct);
        var readable = await ReadableAsync(useCaseId, groupIds, ct);

        List<FollowedRelation> relations = [];
        if (query.InstanceId is not null)
        {
            relations = query.Relations
                .Select(relation => new FollowedRelation(relation.PredicateUri, relation.Direction))
                .Distinct()
                .ToList();
            if (relations.Count == 0 || relations.Any(relation => string.IsNullOrEmpty(relation.PredicateUri)))
                throw new ArgumentException("A relation is required to list the neighbours of an element.");

            await EnsureReadableAsync(useCaseId, query.InstanceId, readable, ct);
        }
        else if (query.ClassificationIds.Count == 0)
        {
            throw new ArgumentException("Either an element with a relation or classifications are required.");
        }

        var classifications = query.ClassificationIds.Count == 0
            ? readable
            : query.ClassificationIds.Where(readable.Contains).ToHashSet(StringComparer.Ordinal);

        var readableProperties = await ReadablePropertiesAsync(useCaseId, groupIds, classifications, ct);

        var page = await navigation.QueryAsync(new InstanceQuery
        {
            UseCaseId = useCaseId,
            NeighboursOf = query.InstanceId,
            Relations = relations,
            InstanceIds = query.InstanceIds,
            ClassificationIds = classifications,
            ReadableProperties = readableProperties,
            Search = query.Search,
            Filters = query.Filters,
            Sort = query.Sort,
            Skip = query.Skip,
            Take = query.Take,
            CountValuesOf = query.CountValuesOf,
        }, ct);

        return new BrowseResult
        {
            Total = page.Total,
            ValueCounts = page.ValueCounts,
            Items = page.Items.Select(item => new BrowseItem
            {
                Id = item.Id,
                Name = item.Name,
                ClassificationId = item.ClassificationId,
                Version = item.Version,
                Properties = item.Properties
                    .Where(property => !string.IsNullOrEmpty(property.Value)
                        && readableProperties.TryGetValue(item.ClassificationId, out var properties)
                        && properties.Contains(property.Key))
                    .ToDictionary(property => property.Key, property => property.Value),
                Via = page.Via.TryGetValue(item.Id, out var via)
                    ? via.Select(relation => new BrowseRelation { PredicateUri = relation.PredicateUri, Direction = relation.Direction }).ToList()
                    : [],
            }).ToList(),
        };
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<RelationCountResult>> CountRelationsAsync(Guid useCaseId, string instanceId, string token, CancellationToken ct = default)
    {
        var groupIds = await userGroupProvider.GetUserGroupIdsAsync(token, ct);
        var readable = await ReadableAsync(useCaseId, groupIds, ct);
        await EnsureReadableAsync(useCaseId, instanceId, readable, ct);

        var counts = await navigation.CountRelationsAsync(useCaseId, instanceId, ct);
        var labels = await ontology.GetRelationLabelsAsync(ct);

        return counts
            .Where(count => readable.Contains(count.ClassificationId))
            .Select(count => new RelationCountResult
            {
                PredicateUri = count.PredicateUri,
                Direction = count.Direction,
                ClassificationId = count.ClassificationId,
                Count = count.Count,
                Label = labels.TryGetValue(count.PredicateUri, out var label) ? label : string.Empty,
            })
            .ToList();
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<ClassificationCount>> CountClassificationsAsync(Guid useCaseId, string token, CancellationToken ct = default)
    {
        var groupIds = await userGroupProvider.GetUserGroupIdsAsync(token, ct);
        var readable = await ReadableAsync(useCaseId, groupIds, ct);
        if (readable.Count == 0)
            return [];

        var counts = await instances.CountInstances(useCaseId, readable, ct);
        var summaries = (await reconstruction.GetClassificationSummariesAsync(ct))
            .GroupBy(summary => summary.Id, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

        return readable
            .Order(StringComparer.Ordinal)
            .Select(id => new ClassificationCount
            {
                ClassificationId = id,
                Name = summaries.TryGetValue(id, out var summary) && !string.IsNullOrEmpty(summary.Name) ? summary.Name : id,
                GuidelineName = summary?.GuidelineName ?? string.Empty,
                Count = counts.GetValueOrDefault(id),
            })
            .ToList();
    }

    /// <summary>The classifications the caller may read in the use case.</summary>
    private async Task<HashSet<string>> ReadableAsync(Guid useCaseId, List<string> groupIds, CancellationToken ct)
    {
        var accessibilities = await accessRightsProvider.GetAccessibilitiesAsync(useCaseId, groupIds, ct);
        return accessibilities
            .Where(entry => entry.Value != Accessibility.None)
            .Select(entry => entry.Key)
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Per classification, the properties the caller may read or write.</summary>
    private async Task<Dictionary<string, IReadOnlyCollection<string>>> ReadablePropertiesAsync(
        Guid useCaseId, List<string> groupIds, IReadOnlyCollection<string> classifications, CancellationToken ct)
    {
        if (classifications.Count == 0)
            return new(StringComparer.Ordinal);

        var rights = await accessRightsProvider.GetAccessRightsAsync(useCaseId, groupIds, classifications.ToList(), ct);
        var readable = classifications.ToDictionary(
            id => id,
            id => (IReadOnlyCollection<string>)rights
                .Where(right => right.ClassificationIdentifier == id
                    && right.Right is PropertyRight.Read or PropertyRight.Write
                    && !string.IsNullOrEmpty(right.PropertyIdentifier))
                .Select(right => right.PropertyIdentifier)
                .ToHashSet(StringComparer.Ordinal),
            StringComparer.Ordinal);
        return readable;
    }

    /// <summary>Throws unless the use case holds the active element and the caller may read its classification.</summary>
    private async Task EnsureReadableAsync(Guid useCaseId, string instanceId, HashSet<string> readable, CancellationToken ct)
    {
        var held = await instances.HeldBy(useCaseId, [instanceId], ct);
        var metadata = held.Count == 0 ? null : (await instances.GetMetadataWithoutValues([instanceId], ct)).GetValueOrDefault(instanceId);
        if (metadata is null || metadata.IsArchived)
            throw new NotFoundException(typeof(InstanceMetaData), instanceId);

        if (!readable.Contains(metadata.ClassificationId))
            throw new UnauthorizedAccessException("You do not have permission to read this element.");
    }
}
