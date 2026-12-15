// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Api.Services;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Enums;

namespace Gaeco.Instance.Api.Mapping;

using Instance = Gaeco.Instance.Domain.Models.Instance;

/// <summary>
/// Maps a graph read from the store to its REST DTO, resolving the classification and guideline
/// names of every node.
/// </summary>
public interface IGraphMapper
{
    /// <summary>
    /// Maps the instances and relations of a graph. The DTO maps its elements when they are
    /// enumerated, i.e. while the response is written.
    /// </summary>
    /// <param name="instances">The instances, each with the accessibility the caller has on it.</param>
    /// <param name="relations">The relations between the instances.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<Dto.Graph> ToDtoAsync(
        IEnumerable<(Instance instance, Accessibility accessibility)> instances,
        IEnumerable<InstanceRelation> relations,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Maps the overview of a graph.
    /// </summary>
    /// <param name="overview">The classifications and the relations between them.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<Dto.GraphOverview> ToDtoAsync(GraphOverview overview, CancellationToken cancellationToken = default);
}

/// <inheritdoc/>
public class GraphMapper(IGuidelineReconstructionService reconstruction) : IGraphMapper
{
    /// <inheritdoc/>
    public async Task<Dto.Graph> ToDtoAsync(
        IEnumerable<(Instance instance, Accessibility accessibility)> instances,
        IEnumerable<InstanceRelation> relations,
        CancellationToken cancellationToken = default)
    {
        var (names, guidelineNames) = await NamesAsync(cancellationToken);

        // Mapped while the response is written, one element at a time: a whole graph of a large use
        // case would otherwise be held twice, as instances and as DTOs.
        return new Dto.Graph
        {
            Instances = instances.Select(entry =>
            {
                var dto = entry.instance.ToDto();
                dto.Accessibility = entry.accessibility;
                dto.ClassificationName = ClassificationName(names, entry.instance.ClassificationId);
                dto.GuidelineName = guidelineNames.GetValueOrDefault(entry.instance.ClassificationId) ?? string.Empty;
                return dto;
            }),
            Relations = relations.Select(ApiMapper.ToDto)
        };
    }

    /// <inheritdoc/>
    public async Task<Dto.GraphOverview> ToDtoAsync(GraphOverview overview, CancellationToken cancellationToken = default)
    {
        var (names, guidelineNames) = await NamesAsync(cancellationToken);

        return new Dto.GraphOverview
        {
            InstanceCount = overview.Classes.Sum(entry => entry.InstanceCount),
            RelationCount = overview.Links.Sum(link => link.Count),
            Classes = overview.Classes.Select(entry => new Dto.GraphOverviewClass
            {
                ClassificationId = entry.ClassificationId,
                ClassificationName = ClassificationName(names, entry.ClassificationId),
                GuidelineName = guidelineNames.GetValueOrDefault(entry.ClassificationId) ?? string.Empty,
                Accessibility = entry.Accessibility,
                InstanceCount = entry.InstanceCount,
            }).ToList(),
            Links = overview.Links.Select(link => new Dto.GraphOverviewLink
            {
                SubjectClassificationId = link.SubjectClassificationId,
                PredicateUri = link.PredicateUri,
                Label = link.Label,
                ObjectClassificationId = link.ObjectClassificationId,
                Count = link.Count,
            }).ToList(),
        };
    }

    /// <summary>
    /// The classification names and the guideline name per classification. Both lookups are cached
    /// by the reconstruction service; read them once per graph.
    /// </summary>
    private async Task<(IReadOnlyDictionary<string, string> Names, Dictionary<string, string> GuidelineNames)> NamesAsync(
        CancellationToken cancellationToken)
    {
        var names = await reconstruction.GetClassificationNamesAsync(cancellationToken);
        var summaries = await reconstruction.GetClassificationSummariesAsync(cancellationToken);

        // First summary per classification wins, as before.
        var guidelineNames = new Dictionary<string, string>();
        foreach (var summary in summaries)
            guidelineNames.TryAdd(summary.Id, summary.GuidelineName);

        return (names, guidelineNames);
    }

    /// <summary>
    /// The classification name for a classification ID. Falls back to the ID itself if the
    /// classification is not (yet) present in any stored guideline, so rendering a graph never
    /// fails just because a name is missing.
    /// </summary>
    private static string ClassificationName(IReadOnlyDictionary<string, string> names, string classificationId) =>
        names.TryGetValue(classificationId, out var name) && !string.IsNullOrEmpty(name)
            ? name
            : classificationId;
}
