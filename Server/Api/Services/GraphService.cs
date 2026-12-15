// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Api.Utilities;
using Gaeco.Instance.Api.Utilities.Provider;
using Gaeco.Instance.Domain.Repositories;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Enums;
using Gaeco.Instance.Domain.Models.Graph;
using Microsoft.EntityFrameworkCore;
using static Gaeco.Instance.Api.Utilities.CypherToLinqTranslator;

namespace Gaeco.Instance.Api.Services;

using Instance = Gaeco.Instance.Domain.Models.Instance;

/// <summary>
/// Reads the graph of a use case: the instances its state topic delivered, of the classifications
/// the use case has access rights on, each with the accessibility the rights give, and the relations
/// between them.
/// </summary>
public interface IGraphService
{
    /// <summary>
    /// Gets the graph of a use case.
    /// </summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="ct">Cancels the read, e.g. when the caller is gone.</param>
    Task<GraphResult> GetGraphAsync(Guid useCaseId, CancellationToken ct = default);

    /// <summary>
    /// Gets the part of the graph of a use case that matches a Cypher-style query. Instances the
    /// caller may read come with their property values.
    /// </summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="textQuery">The Cypher-style query.</param>
    /// <param name="token">The bearer token of the caller, for the caller's user groups.</param>
    /// <param name="ct">Cancels the read, e.g. when the caller is gone.</param>
    /// <exception cref="FormatException">The query could not be interpreted.</exception>
    Task<GraphResult> GetFilteredGraphAsync(Guid useCaseId, string textQuery, string token, CancellationToken ct = default);

    /// <summary>
    /// Gets what a large graph is entered by: how many instances each classification of the use
    /// case has, and how many relations of each predicate lead from one to another.
    /// </summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="ct">Cancels the read, e.g. when the caller is gone.</param>
    Task<GraphOverview> GetOverviewAsync(Guid useCaseId, CancellationToken ct = default);

    /// <summary>
    /// Gets the part of the graph of a use case made of the instances of some classifications, with
    /// every relation that touches them. Classifications without a right in the use case are left out.
    /// </summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="classificationIds">The classifications.</param>
    /// <param name="ct">Cancels the read, e.g. when the caller is gone.</param>
    Task<GraphResult> GetClassesGraphAsync(Guid useCaseId, IReadOnlyCollection<string> classificationIds, CancellationToken ct = default);

    /// <summary>
    /// Gets the part of the graph of a use case made of some instances, with every relation that
    /// touches them: what changed in the graph, read again after a change was announced. An instance
    /// of a classification without a right in the use case is left out, as from the whole graph.
    /// </summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="instanceIds">The instances; IDs of no instance are left out.</param>
    /// <param name="ct">Cancels the read, e.g. when the caller is gone.</param>
    Task<GraphResult> GetGraphPartAsync(Guid useCaseId, IReadOnlyCollection<string> instanceIds, CancellationToken ct = default);

    /// <summary>
    /// Gets an instance with its direct neighbours and the relations between them, all of
    /// classifications with a right in the use case.
    /// </summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="instanceId">The instance.</param>
    /// <param name="limit">The most neighbours returned; the rest is only counted.</param>
    /// <param name="ct">Cancels the read, e.g. when the caller is gone.</param>
    /// <returns>The neighbourhood, or <c>null</c> when the instance is not part of the graph of the use case.</returns>
    Task<NeighbourhoodResult?> GetNeighbourhoodAsync(Guid useCaseId, string instanceId, int limit, CancellationToken ct = default);

    /// <summary>
    /// Finds the instances of the use case whose name contains a text, or whose ID is that text.
    /// </summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="text">The text, case insensitive.</param>
    /// <param name="take">The most instances returned.</param>
    /// <param name="ct">Cancels the read, e.g. when the caller is gone.</param>
    Task<GraphResult> SearchAsync(Guid useCaseId, string text, int take, CancellationToken ct = default);

    /// <summary>
    /// The archived instances of the classifications with a right in the use case, the most recently
    /// archived first.
    /// </summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="take">The most instances returned.</param>
    /// <param name="ct">Cancels the read.</param>
    Task<IReadOnlyList<InstanceMetaData>> GetArchivedAsync(Guid useCaseId, int take, CancellationToken ct = default);
}

/// <summary>
/// The classifications of a graph with their number of instances, and the relations between them
/// counted per predicate.
/// </summary>
/// <param name="Classes">The classifications with instances.</param>
/// <param name="Links">The relations between them, counted per subject classification, predicate and object classification.</param>
public sealed record GraphOverview(IReadOnlyList<GraphOverviewClass> Classes, IReadOnlyList<GraphOverviewLink> Links);

/// <summary>A classification of a graph overview.</summary>
/// <param name="ClassificationId">The classification.</param>
/// <param name="Accessibility">The accessibility the rights of the use case give on it.</param>
/// <param name="InstanceCount">How many instances it has.</param>
public sealed record GraphOverviewClass(string ClassificationId, Accessibility Accessibility, int InstanceCount);

/// <summary>The relations of one predicate from the instances of one classification to those of another.</summary>
/// <param name="SubjectClassificationId">The classification of the subjects.</param>
/// <param name="PredicateUri">The predicate.</param>
/// <param name="Label">The label of the predicate from the ontologies, if there is one.</param>
/// <param name="ObjectClassificationId">The classification of the objects.</param>
/// <param name="Count">How many relations there are.</param>
public sealed record GraphOverviewLink(
    string SubjectClassificationId, string PredicateUri, string? Label, string ObjectClassificationId, int Count);

/// <summary>
/// A part of a graph around one instance, and how many neighbours it has in all.
/// </summary>
public class NeighbourhoodResult : GraphResult
{
    /// <summary>How many neighbours the instance has, including those left out.</summary>
    public int NeighbourCount { get; set; }
}

/// <summary>
/// A graph: its instances, each with the accessibility the caller has on it, and its relations.
/// </summary>
public class GraphResult
{
    /// <summary>The nodes of the graph.</summary>
    public IEnumerable<(Instance instance, Accessibility accessibility)> Instances { get; set; } = [];

    /// <summary>The relations of the graph.</summary>
    public IEnumerable<InstanceRelation> Relations { get; set; } = [];
}

/// <inheritdoc/>
public class GraphService(
    ILogger<GraphService> logger,
    IInstanceRepository repository,
    IAccessRightsProvider accessRightsProvider,
    IUserGroupProvider userGroupProvider,
    ICypherToLinqTranslator cypherTranslator,
    IOntologyProvider ontologyProvider) : IGraphService
{
    /// <inheritdoc/>
    public async Task<GraphResult> GetGraphAsync(Guid useCaseId, CancellationToken ct = default)
    {
        // Only the instances of classifications with a right in the use case are part of its graph.
        var accessibilities = await AccessibilitiesAsync(useCaseId, ct);
        return await ReadClassesAsync(useCaseId, accessibilities, accessibilities.Keys, ct);
    }

    /// <inheritdoc/>
    public async Task<GraphOverview> GetOverviewAsync(Guid useCaseId, CancellationToken ct = default)
    {
        var accessibilities = await AccessibilitiesAsync(useCaseId, ct);

        var counts = await repository.CountInstances(useCaseId, accessibilities.Keys, ct);
        var links = await repository.CountRelations(useCaseId, counts.Keys.ToList(), ct);
        var labels = await ontologyProvider.GetRelationLabelsAsync(ct);

        return new GraphOverview(
            counts
                .Select(count => new GraphOverviewClass(count.Key, accessibilities[count.Key], count.Value))
                .OrderByDescending(entry => entry.InstanceCount)
                .ToList(),
            links
                .Select(link => new GraphOverviewLink(
                    link.SubjectClassificationId,
                    link.PredicateUri,
                    labels.GetValueOrDefault(link.PredicateUri),
                    link.ObjectClassificationId,
                    link.Count))
                .OrderByDescending(entry => entry.Count)
                .ToList());
    }

    /// <inheritdoc/>
    public async Task<GraphResult> GetClassesGraphAsync(
        Guid useCaseId, IReadOnlyCollection<string> classificationIds, CancellationToken ct = default)
    {
        var accessibilities = await AccessibilitiesAsync(useCaseId, ct);
        return await ReadClassesAsync(useCaseId, accessibilities, classificationIds.Where(accessibilities.ContainsKey).ToList(), ct);
    }

    /// <inheritdoc/>
    public async Task<GraphResult> GetGraphPartAsync(
        Guid useCaseId, IReadOnlyCollection<string> instanceIds, CancellationToken ct = default)
    {
        var accessibilities = await AccessibilitiesAsync(useCaseId, ct);
        return await ToResultAsync(await repository.GetGraphPart(useCaseId, instanceIds, accessibilities.Keys, ct), accessibilities, ct);
    }

    /// <inheritdoc/>
    public async Task<NeighbourhoodResult?> GetNeighbourhoodAsync(
        Guid useCaseId, string instanceId, int limit, CancellationToken ct = default)
    {
        var accessibilities = await AccessibilitiesAsync(useCaseId, ct);

        var neighbourhood = await repository.GetNeighbourhood(useCaseId, instanceId, accessibilities.Keys, limit, ct);
        if (neighbourhood is null)
            return null;

        var relations = neighbourhood.Relations.ToList();
        await EnrichRelationLabelsAsync(relations, ct);

        return new NeighbourhoodResult
        {
            Instances = CreateInstanceTuples([neighbourhood.Center, .. neighbourhood.Neighbours], accessibilities),
            Relations = relations,
            NeighbourCount = neighbourhood.NeighbourCount,
        };
    }

    /// <inheritdoc/>
    public async Task<GraphResult> SearchAsync(Guid useCaseId, string text, int take, CancellationToken ct = default)
    {
        var accessibilities = await AccessibilitiesAsync(useCaseId, ct);
        var found = await repository.SearchInstances(useCaseId, accessibilities.Keys, text, take, ct);

        return new GraphResult { Instances = CreateInstanceTuples(found.ToList(), accessibilities) };
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<InstanceMetaData>> GetArchivedAsync(Guid useCaseId, int take, CancellationToken ct = default)
    {
        var accessibilities = await AccessibilitiesAsync(useCaseId, ct);
        return await repository.GetArchived(useCaseId, accessibilities.Keys, take, ct);
    }

    /// <summary>The accessibility per classification with a right in the use case.</summary>
    private async Task<Dictionary<string, Accessibility>> AccessibilitiesAsync(Guid useCaseId, CancellationToken ct) =>
        new(await accessRightsProvider.GetUseCaseAccessibilitiesAsync(useCaseId, ct), StringComparer.Ordinal);

    /// <summary>
    /// The instances of the given classifications with every relation that touches them.
    /// </summary>
    private async Task<GraphResult> ReadClassesAsync(
        Guid useCaseId, Dictionary<string, Accessibility> accessibilities, IReadOnlyCollection<string> classificationIds, CancellationToken ct) =>
        await ToResultAsync(await repository.GetGraph(useCaseId, classificationIds, ct), accessibilities, ct);

    /// <summary>The instances of a part of the graph with their accessibility, and its labelled relations.</summary>
    private async Task<GraphResult> ToResultAsync(
        GraphPart part, Dictionary<string, Accessibility> accessibilities, CancellationToken ct)
    {
        await EnrichRelationLabelsAsync(part.Relations, ct);

        return new GraphResult
        {
            Instances = CreateInstanceTuples(part.Instances, accessibilities),
            Relations = part.Relations
        };
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The parts of the condition that read only the predicate, only the subject or only the object
    /// narrow what is read (see <see cref="RelationFilter"/>); the whole condition is applied to
    /// that. Without such a part, every instance of the use case is read.
    /// </remarks>
    public async Task<GraphResult> GetFilteredGraphAsync(Guid useCaseId, string textQuery, string token, CancellationToken ct = default)
    {
        // Before the graph is read: a query that cannot be interpreted fails without reading it.
        var (translationResult, filter) = Translate(textQuery);

        var accessibilities = await AccessibilitiesAsync(useCaseId, ct);

        // Values are loaded only for a query that reads them, of the classifications the caller may read.
        IReadOnlySet<string> readable = filter.ReadsProperties
            ? await ReadableClassificationsAsync(useCaseId, token, ct)
            : new HashSet<string>(StringComparer.Ordinal);

        var (filteredInstances, filteredRelations) = await CandidatesAsync(useCaseId, accessibilities, filter, readable, ct);

        if (filter.ReadsProperties)
            await FillValues(filteredInstances, readable, ct);

        var queryResult = ApplyFilter(translationResult, filter, filteredInstances, filteredRelations);

        var relationsList = queryResult.DetailedRelations.ToList();

        filteredInstances = FilterInstances(relationsList, queryResult.TranslationResult);

        var instanceTuples = CreateInstanceTuples(filteredInstances, accessibilities);

        var responseRelations = queryResult.TranslationResult.ReturnContainsPredicate
            ? relationsList.Select(relation => new InstanceRelation
            {
                SubjectId = relation.SubjectInstance != null ? relation.SubjectInstance.Id : string.Empty,
                PredicateUri = relation.Predicate != null ? relation.Predicate.Label : string.Empty,
                ObjectId = relation.ObjectInstance != null ? relation.ObjectInstance.Id : string.Empty
            }).ToList()
            : new List<InstanceRelation>();

        await EnrichRelationLabelsAsync(responseRelations, ct);

        return new GraphResult
        {
            Instances = instanceTuples.ToList(),
            Relations = responseRelations
        };
    }

    /// <summary>
    /// The relations a filtered graph is chosen from, with the instances read at their ends: those
    /// the parts of the filter on predicate, subject and object leave, or else all of the use case.
    /// </summary>
    private async Task<(List<Instance> Instances, List<InstanceRelation> Relations)> CandidatesAsync(
        Guid useCaseId, Dictionary<string, Accessibility> accessibilities, RelationFilter filter, IReadOnlySet<string> readable, CancellationToken ct)
    {
        if (!filter.ReadsRelations)
        {
            var known = filter.NarrowsPredicates ? await repository.GetPredicates(ct) : [];
            var predicates = filter.NarrowsPredicates ? filter.Predicates(known) : null;
            var subject = filter.Subject;
            var @object = filter.Object;

            // The edges of a predicate are read in every use case: for most predicates, reading the
            // instances of this one is less.
            if (subject is null && @object is null && predicates is not null && predicates.Count * 2 > known.Count)
                predicates = null;
            if (predicates is not null || subject is not null || @object is not null)
            {
                var part = await repository.GetRelationCandidates(useCaseId, accessibilities.Keys, new RelationCandidateQuery
                {
                    Predicates = predicates,
                    Subject = subject,
                    Object = @object,
                    ReadableClassifications = readable,
                }, ct);
                return (part.Instances.ToList(), part.Relations.ToList());
            }
        }

        var instances = (await repository.GetInstances(useCaseId, accessibilities.Keys, ct: ct)).ToList();
        return (instances, PreFilterRelationsByRelevance(instances));
    }

    /// <summary>The classifications whose values the caller may read in the use case.</summary>
    private async Task<IReadOnlySet<string>> ReadableClassificationsAsync(Guid useCaseId, string token, CancellationToken ct)
    {
        var groupIds = await userGroupProvider.GetUserGroupIdsAsync(token, ct);
        var accessibilities = await accessRightsProvider.GetAccessibilitiesAsync(useCaseId, groupIds, ct);
        return accessibilities.Keys.ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// Sets the optional display <see cref="InstanceRelation.Label"/> on each relation from the
    /// ontology, keyed by its predicate URI. Relations stay identified by URI; the label is display-only.
    /// </summary>
    private async Task EnrichRelationLabelsAsync(IEnumerable<InstanceRelation> relations, CancellationToken ct)
    {
        var labelByUri = await ontologyProvider.GetRelationLabelsAsync(ct);

        foreach (var relation in relations)
        {
            if (!string.IsNullOrEmpty(relation.PredicateUri) && labelByUri.TryGetValue(relation.PredicateUri, out var label))
                relation.Label = label;
        }
    }

    /// <summary>
    /// Filters relations to only those pertinent for the filtered instances.
    /// </summary>
    /// <param name="instances">Filtered instances.</param>
    /// <returns>Relations relevant for response.</returns>
    private static List<InstanceRelation> PreFilterRelationsByRelevance(IEnumerable<Instance> instances)
    {
        IEnumerable<InstanceRelation> allRelations = instances.SelectMany(i => i.Relations).Distinct();
        var instanceIds = instances.Select(instance => instance.Id).ToHashSet();

        return allRelations
            .Where(relation => instanceIds.Contains(relation.SubjectId) || instanceIds.Contains(relation.ObjectId))
            .ToList();
    }

    /// <summary>
    /// Translates the Cypher-style query to a Linq condition on the relations and parses it.
    /// </summary>
    /// <param name="textQuery">Cypher-style query string.</param>
    /// <exception cref="FormatException">The query could not be interpreted.</exception>
    private (TranslationResult Translation, RelationFilter Filter) Translate(string textQuery)
    {
        try
        {
            var translationResult = cypherTranslator.InterpreteCypher(textQuery, new CypherToLinqTranslator.RelationVariableNames
            {
                Subject = nameof(DetailedRelation.SubjectInstance),
                Predicate = nameof(DetailedRelation.Predicate),
                Object = nameof(DetailedRelation.ObjectInstance)
            });

            return (translationResult, RelationFilter.Parse(translationResult.LinqWhere));
        }
        catch (Exception ex)
        {
            throw new FormatException("The query could not be interpreted.", ex);
        }
    }

    /// <summary>
    /// Applies the translated query on the relations of the instances.
    /// </summary>
    /// <param name="translationResult">The translated query.</param>
    /// <param name="filter">The parsed condition of the query.</param>
    /// <param name="filteredInstances">The instances read; an end of a relation that is none of them is a placeholder.</param>
    /// <param name="filteredRelations">The relations read.</param>
    /// <returns>Packaged query result with translation information.</returns>
    private QueryResult ApplyFilter(
        TranslationResult translationResult, RelationFilter filter, List<Instance> filteredInstances, List<InstanceRelation> filteredRelations)
    {
        var instancesById = new Dictionary<string, Instance>();
        foreach (var instance in filteredInstances)
            instancesById.TryAdd(instance.Id, instance);

        var detailedRelations = filteredRelations
            .Select(relation => new DetailedRelation
            {
                SubjectInstance = instancesById.GetValueOrDefault(relation.SubjectId) ?? new Instance(),
                Predicate = new ReducedRelation { Label = relation.PredicateUri },
                ObjectInstance = instancesById.GetValueOrDefault(relation.ObjectId) ?? new Instance()
            });

        logger.LogDebug("Filtering the graph with {LinqWhere}", translationResult.LinqWhere);

        return new QueryResult
        {
            TranslationResult = translationResult,
            DetailedRelations = detailedRelations.Where(filter.Matches)
        };
    }

    /// <summary>
    /// Gives the instances of readable classifications their stored values.
    /// </summary>
    /// <param name="instances">The instances read.</param>
    /// <param name="readable">The classifications whose values the caller may read.</param>
    /// <param name="ct">Cancels the read.</param>
    private async Task FillValues(List<Instance> instances, IReadOnlySet<string> readable, CancellationToken ct)
    {
        var readableInstances = instances.Where(instance => readable.Contains(instance.ClassificationId)).ToList();
        if (readableInstances.Count == 0)
            return;

        var metadataById = await repository.GetMetadata(readableInstances.Select(instance => instance.Id).ToList(), ct);

        foreach (var instance in readableInstances)
            instance.Properties = metadataById.TryGetValue(instance.Id, out var metadata) ? metadata.Properties : [];
    }

    /// <summary>
    /// Pairs each instance with the <see cref="Accessibility"/> of its classification.
    /// </summary>
    /// <param name="filteredInstances">Instances after filtering, all of a classification in <paramref name="accessibilities"/>.</param>
    /// <param name="accessibilities">The accessibility per classification identifier.</param>
    /// <returns>Tuple of instance and its accessibility.</returns>
    private static List<(Instance, Accessibility)> CreateInstanceTuples(
        IEnumerable<Instance> filteredInstances, Dictionary<string, Accessibility> accessibilities)
    {
        return filteredInstances
            .Select(instance => (instance, accessibilities.GetValueOrDefault(instance.ClassificationId, Accessibility.None)))
            .ToList();
    }

    /// <summary>
    /// Applies the result of Cypher-translation to filter instances (e.g. subject/object selection).
    /// </summary>
    /// <param name="relationsList">List of processed relations.</param>
    /// <param name="translationResult">Translation outcome indicates which entity to contain.</param>
    /// <returns>Instances for the response.</returns>
    private static List<Instance> FilterInstances(List<DetailedRelation> relationsList, TranslationResult translationResult)
    {
        foreach (var relation in relationsList)
        {
            relation.SubjectInstance = translationResult.ReturnContainsSubject
                ? relation.SubjectInstance
                : new Instance();

            relation.Predicate = translationResult.ReturnContainsPredicate
                ? relation.Predicate
                : new ReducedRelation();

            relation.ObjectInstance = translationResult.ReturnContainsObject
                ? relation.ObjectInstance
                : new Instance();
        }
        // Gather all (filtered) subject and object instances, remove empty and duplicates
        return relationsList
            .SelectMany(relation => new[] { relation.SubjectInstance, relation.ObjectInstance })
            .OfType<Instance>()
            .Where(instance => !string.IsNullOrEmpty(instance.ClassificationId))
            .DistinctBy(instance => instance.Id)
            .ToList();
    }

    /// <summary>
    /// Helper class to group the query result from cypher translation and filter application.
    /// </summary>
    private class QueryResult
    {
        /// <summary>
        /// Gets or sets the resulting detailed relations after query/filter.
        /// </summary>
        public IEnumerable<DetailedRelation> DetailedRelations { get; set; } = [];

        /// <summary>
        /// Gets or sets the cypher-to-linq translation outcomes.
        /// </summary>
        public TranslationResult TranslationResult { get; set; } = new TranslationResult();
    }
}
