// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Graph;

namespace Gaeco.Instance.Domain.Repositories;

using Instance = Gaeco.Instance.Domain.Models.Instance;

/// <summary>
/// Defines the repository for managing instances and their relationships.
/// </summary>
/// <remarks>
/// The graph is shared: every node and edge exists once. A use case holds the nodes and relations
/// its state topic delivered (<see cref="InstanceMembership"/>, <see cref="RelationMembership"/>),
/// and its reads show the active nodes it holds and the edges between them.
/// </remarks>
public interface IInstanceRepository
{

    /// <summary>
    /// Gets all instances asynchronously.
    /// </summary>
    /// <param name="withMetadata">A flag to indicate whether to include metadata for the instances. The default is false.</param>
    /// <param name="ct">Cancels the read.</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains a collection of all instances.</returns>
    public Task<IEnumerable<Instance>> GetInstances(bool withMetadata = false, CancellationToken ct = default);

    /// <summary>
    /// Gets the instances of the given classifications a use case holds, each with the relations it
    /// is subject or object of among the instances the use case holds - also those to instances of
    /// other classifications.
    /// </summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="classificationIds">The classification identifiers, e.g. those a use case has rights on.</param>
    /// <param name="withMetadata">A flag to indicate whether to include metadata for the instances. The default is false.</param>
    /// <param name="ct">Cancels the read.</param>
    public Task<IEnumerable<Instance>> GetInstances(
        Guid useCaseId, IReadOnlyCollection<string> classificationIds, bool withMetadata = false, CancellationToken ct = default);

    /// <summary>
    /// Gets the instances of the given classifications a use case holds, with every relation that
    /// touches them among the instances it holds, each relation once - also those to and from
    /// instances of other classifications.
    /// </summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="classificationIds">The classification identifiers, e.g. those a use case has rights on.</param>
    /// <param name="ct">Cancels the read.</param>
    /// <remarks>What the graph of a use case is read with: one row per instance, no metadata.</remarks>
    public Task<GraphPart> GetGraph(Guid useCaseId, IReadOnlyCollection<string> classificationIds, CancellationToken ct = default);

    /// <summary>
    /// Gets the instances with the given IDs that a use case holds and that are of one of the given
    /// classifications, with every relation that touches them among the instances it holds, each
    /// relation once. An ID of no such instance is left out.
    /// </summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="ids">The instance IDs.</param>
    /// <param name="classificationIds">The classifications the instances may have.</param>
    /// <param name="ct">Cancels the read.</param>
    public Task<GraphPart> GetGraphPart(
        Guid useCaseId, IReadOnlyCollection<string> ids, IReadOnlyCollection<string> classificationIds, CancellationToken ct = default);

    /// <summary>
    /// Gets the relations of a use case that <paramref name="query"/> asks for, among those
    /// <see cref="GetInstances(Guid, IReadOnlyCollection{string}, bool, CancellationToken)"/> hands its
    /// instances: both ends active and held by the use case, at least one an instance read, that is
    /// an active instance of the given classifications. Each relation comes once, with those of its
    /// ends that are instances read, without relations and values.
    /// </summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="classificationIds">The classifications of the instances read.</param>
    /// <param name="query">The predicates and the conditions on subject and object.</param>
    /// <param name="ct">Cancels the read.</param>
    public Task<GraphPart> GetRelationCandidates(
        Guid useCaseId, IReadOnlyCollection<string> classificationIds, RelationCandidateQuery query, CancellationToken ct = default);

    /// <summary>Every predicate a relation in the graph may have, of every use case.</summary>
    /// <param name="ct">Cancels the read.</param>
    public Task<IReadOnlyList<string>> GetPredicates(CancellationToken ct = default);

    /// <summary>
    /// How many active instances each of the given classifications has, in a use case or, without
    /// one, in the whole graph. A classification without instances is missing from the result.
    /// </summary>
    /// <param name="useCaseId">The use case, or <c>null</c> for the whole graph.</param>
    /// <param name="classificationIds">The classification identifiers.</param>
    /// <param name="ct">Cancels the read.</param>
    public Task<IReadOnlyDictionary<string, int>> CountInstances(
        Guid? useCaseId, IReadOnlyCollection<string> classificationIds, CancellationToken ct = default);

    /// <summary>
    /// How many relations a use case holds of each predicate from its active instances of one of the
    /// given classifications to those of another of them.
    /// </summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="classificationIds">The classification identifiers.</param>
    /// <param name="ct">Cancels the read.</param>
    public Task<IReadOnlyList<ClassLink>> CountRelations(
        Guid useCaseId, IReadOnlyCollection<string> classificationIds, CancellationToken ct = default);

    /// <summary>
    /// An instance a use case holds with its direct neighbours among the instances of the given
    /// classifications the use case holds.
    /// </summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="id">The ID of the instance.</param>
    /// <param name="classificationIds">The classifications the instance and its neighbours may have.</param>
    /// <param name="limit">The most neighbours returned; the rest is only counted.</param>
    /// <param name="ct">Cancels the read.</param>
    /// <returns>The neighbourhood, or <c>null</c> when the use case does not hold the instance or it is of another classification.</returns>
    public Task<Neighbourhood?> GetNeighbourhood(
        Guid useCaseId, string id, IReadOnlyCollection<string> classificationIds, int limit, CancellationToken ct = default);

    /// <summary>
    /// The instances of the given classifications a use case holds whose name contains
    /// <paramref name="text"/>, or whose ID is <paramref name="text"/>, ordered by name. Without relations.
    /// </summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="classificationIds">The classifications searched.</param>
    /// <param name="text">The text searched for, case insensitive.</param>
    /// <param name="take">The most instances returned.</param>
    /// <param name="ct">Cancels the read.</param>
    public Task<IReadOnlyList<Instance>> SearchInstances(
        Guid useCaseId, IReadOnlyCollection<string> classificationIds, string text, int take, CancellationToken ct = default);

    /// <summary>Which of the given instances a use case holds.</summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="ids">The instance IDs.</param>
    /// <param name="ct">Cancels the read.</param>
    public Task<IReadOnlySet<string>> HeldBy(Guid useCaseId, IReadOnlyCollection<string> ids, CancellationToken ct = default);

    /// <summary>
    /// The use cases holding each of the given instances, each with the generation it holds it in; an
    /// instance no use case holds is missing.
    /// </summary>
    /// <param name="ids">The instance IDs.</param>
    /// <param name="ct">Cancels the read.</param>
    public Task<IReadOnlyDictionary<string, IReadOnlyDictionary<Guid, long>>> GetMemberships(
        IReadOnlyCollection<string> ids, CancellationToken ct = default);

    /// <summary>Whether a use case holds any instance or relation.</summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="ct">Cancels the read.</param>
    public Task<bool> HoldsAny(Guid useCaseId, CancellationToken ct = default);

    /// <summary>The highest generation a use case holds an instance or a relation in; 0 if it holds none.</summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="ct">Cancels the read.</param>
    public Task<long> HighestGeneration(Guid useCaseId, CancellationToken ct = default);

    /// <summary>What the use cases hold of the given relations; a relation no use case holds is missing.</summary>
    /// <param name="relations">The relations by subject, predicate and object.</param>
    /// <param name="ct">Cancels the read.</param>
    public Task<IReadOnlyList<RelationMembership>> GetRelationMemberships(
        IReadOnlyCollection<(string SubjectId, string PredicateUri, string ObjectId)> relations, CancellationToken ct = default);

    /// <summary>The use cases holding instances of the given classifications.</summary>
    /// <param name="classificationIds">The classification identifiers.</param>
    /// <param name="ct">Cancels the read.</param>
    public Task<IReadOnlyList<Guid>> UseCasesHolding(IReadOnlyCollection<string> classificationIds, CancellationToken ct = default);

    /// <summary>
    /// Gets a specific instance by its unique identifier.
    /// </summary>
    /// <param name="id">The unique identifier of the instance.</param>
    /// <param name="ct">Cancels the read.</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the instance if found; otherwise, <c>null</c>.</returns>
    public Task<Instance?> GetInstance(string id, CancellationToken ct = default);

    /// <summary>
    /// Updates an existing instance with the specified ID.
    /// </summary>
    /// <param name="id">The unique identifier of the instance to update.</param>
    /// <param name="name">The new name for the instance.</param>
    /// <param name="data">The new data to associate with the instance.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    public Task UpdateInstance(string id, string name, Dictionary<string, string> data);

    /// <summary>
    /// Create a new instance with given name, classificationId and data.
    /// </summary>
    /// <param name="name">The name of the instance.</param>
    /// <param name="classificationId">The classification id of the instance.</param>
    /// <param name="data">The data of the instance.</param>
    /// <param name="id">The id of the instance.</param>
    public Task CreateInstance(string name, string classificationId, Dictionary<string, string> data, string id);

    /// <summary>
    /// Create a new instance belonging to a use case.
    /// </summary>
    /// <param name="name">The name of the instance.</param>
    /// <param name="classificationId">The classification id of the instance.</param>
    /// <param name="data">The data of the instance.</param>
    /// <param name="id">The id of the instance.</param>
    /// <param name="useCaseId">The use case the instance belongs to; <c>null</c> for none.</param>
    public Task CreateInstance(
        string name,
        string classificationId,
        Dictionary<string, string> data,
        string id,
        Guid? useCaseId);

    /// <summary>
    /// Create a new instance with given name, classificationId and data.
    /// </summary>
    /// <param name="name">The name of the instance.</param>
    /// <param name="classificationId">The classification id of the instance.</param>
    /// <param name="data">The data of the instance.</param>
    /// <returns>Id of the created instance.</returns>
    public Task<string> CreateInstance(string name, string classificationId, Dictionary<string, string> data);

    /// <summary>
    /// Delete the instance with the given id with all relations.
    /// </summary>
    /// <param name="id">The id of the node.</param>
    public Task DeleteInstance(string id);

    /// <summary>
    /// Deletes every instance (graph vertex with all its relations, plus its metadata and what the
    /// use cases hold of it) whose classification is in <paramref name="classificationIds"/>, found
    /// in either store. Idempotent.
    /// </summary>
    /// <param name="classificationIds">The classification IDs whose instances should be deleted.</param>
    /// <returns>The deleted instances, once per use case that held them; with no use case if none did.</returns>
    public Task<IReadOnlyList<DeletedInstance>> DeleteInstancesByClassificationIds(IEnumerable<string> classificationIds);

    /// <summary>
    /// Takes up to <paramref name="count"/> instances out of a use case, with the relations it holds
    /// at them, and deletes those no other use case holds: each vertex with its edges, its metadata
    /// row, and what other use cases hold of its relations. Called until it returns none, so that a
    /// large use case is removed in steps. Idempotent.
    /// </summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="below">Only the instances the use case holds in a lower generation; all if <c>null</c>.</param>
    /// <param name="count">How many instances one call takes out at most.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>The instances taken out, and of them those deleted; empty once the use case holds none.</returns>
    public Task<UseCaseRemoval> DeleteInstancesOfUseCase(Guid useCaseId, long? below, int count, CancellationToken ct = default);

    /// <summary>
    /// Takes up to <paramref name="count"/> relations out of a use case and deletes the edges of those
    /// no other use case holds. Called until it returns none.
    /// </summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="below">Only the relations the use case holds in a lower generation; all if <c>null</c>.</param>
    /// <param name="count">How many relations one call takes out at most.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>How many relations were taken out, and those no use case holds any more.</returns>
    public Task<RelationRemoval> DeleteRelationsOfUseCase(Guid useCaseId, long? below, int count, CancellationToken ct = default);

    /// <summary>
    /// Delete all relations of the instance with the given id.
    /// </summary>
    /// <param name="id">The id of the node.</param>
    public Task DeleteRelations(string id);

    /// <summary>
    /// Delete a specific relation between two instances, identified by subject, object and predicate URI.
    /// Only the edge whose type matches <paramref name="predicateUri"/> is removed; other relations
    /// between the same pair are left intact.
    /// </summary>
    /// <param name="subjectId">The id of the subject node.</param>
    /// <param name="objectId">The id of the object node.</param>
    /// <param name="predicateUri">The canonical ontology property URI identifying the relation (the edge type).</param>
    /// <returns></returns>
    public Task DeleteRelation(string subjectId, string objectId, string predicateUri);

    /// <summary>
    /// Creates a single relationship with a label between a subject and an object instance.
    /// </summary>
    /// <param name="subjectId">The unique identifier of the subject instance.</param>
    /// <param name="objectId">The unique identifier of the object instance.</param>
    /// <param name="predicateUri">The canonical ontology property URI identifying the relationship.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    public Task CreateRelation(string subjectId, string objectId, string predicateUri) => CreateRelations((subjectId, objectId, predicateUri));

    /// <summary>
    /// Creates multiple relationships based on a collection of 3-tuples.
    /// </summary>
    /// <param name="relations">An enumerable of 3-tuples, each representing a relationship with a subject ID, an object ID, and a predicate URI.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    public Task CreateRelation(IEnumerable<(string subjectId, string objectId, string predicateUri)> relations) => CreateRelations(relations.ToArray());

    /// <summary>
    /// Creates one or more relationships from a parameter array of 3-tuples.
    /// </summary>
    /// <param name="relations">A parameter array of 3-tuples, each representing a relationship to be created.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    public Task CreateRelations(params (string subjectId, string objectId, string predicateUri)[] relations)
        => CreateRelations(
            relations.Select(relation =>
                new InstanceRelation()
                {
                    SubjectId = relation.subjectId,
                    ObjectId = relation.objectId,
                    PredicateUri = relation.predicateUri
                }));

    /// <summary>
    /// Creates multiple relationships from a collection of <see cref="InstanceRelation"/> objects.
    /// </summary>
    /// <param name="relations">An enumerable of <see cref="InstanceRelation"/> objects to be created.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    public Task CreateRelations(IEnumerable<InstanceRelation> relations) => CreateRelations(relations.ToArray());

    /// <summary>
    /// Creates multiple relationships from a parameter array of <see cref="InstanceRelation"/> objects.
    /// </summary>
    /// <param name="relations">A parameter array of <see cref="InstanceRelation"/> objects, each representing a relationship to be created.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    public Task CreateRelations(params InstanceRelation[] relations);

    /// <summary>
    /// The stored metadata of one instance, or <c>null</c> when no instance has that ID.
    /// </summary>
    /// <param name="id">The GUID of the instance.</param>
    /// <param name="ct">Cancels the read.</param>
    /// <remarks>
    /// The lookup every incoming node event starts with: it says whether the node is new, and what
    /// classification it was stored under, which is what an upsert is checked against.
    /// </remarks>
    public Task<InstanceMetaData?> GetMetadata(string id, CancellationToken ct = default);

    /// <summary>
    /// The metadata of several instances in one query, keyed by instance ID. An ID without an
    /// instance is missing from the result.
    /// </summary>
    /// <param name="ids">The GUIDs of the instances.</param>
    /// <param name="ct">Cancels the read.</param>
    /// <remarks>
    /// What a batch of graph events reads up front, so the events in it need no lookup of their own.
    /// </remarks>
    public Task<IReadOnlyDictionary<string, InstanceMetaData>> GetMetadata(IReadOnlyCollection<string> ids, CancellationToken ct = default);

    /// <summary>
    /// <see cref="GetMetadata(IReadOnlyCollection{string}, CancellationToken)"/> with the ID, name,
    /// classification, version and status only: the values and the archive details stay empty.
    /// </summary>
    /// <param name="ids">The GUIDs of the instances.</param>
    /// <param name="ct">Cancels the read.</param>
    /// <remarks>
    /// For checks whether a node is stored, which need not read and parse its values.
    /// Not to be staged: a row written from it would lose its values.
    /// </remarks>
    public Task<IReadOnlyDictionary<string, InstanceMetaData>> GetMetadataWithoutValues(IReadOnlyCollection<string> ids, CancellationToken ct = default);

    /// <summary>
    /// The metadata of every instance of the given classifications.
    /// </summary>
    /// <param name="classificationIds">The classification identifiers.</param>
    /// <param name="ct">Cancels the read.</param>
    public Task<IReadOnlyList<InstanceMetaData>> GetMetadataOfClassifications(
        IReadOnlyCollection<string> classificationIds, CancellationToken ct = default);

    /// <summary>
    /// Every relation the given instances are subject or object of, each once, with the
    /// classifications of both ends.
    /// </summary>
    /// <param name="ids">The GUIDs of the instances.</param>
    /// <param name="ct">Cancels the read.</param>
    public Task<IReadOnlyList<ClassifiedRelation>> GetRelations(IReadOnlyCollection<string> ids, CancellationToken ct = default);

    /// <summary>
    /// Stages the state of a node as the event router publishes it: creates the instance if it does
    /// not exist yet, otherwise replaces its values, version, status and provenance. Written by
    /// <see cref="FlushStaged"/>.
    /// </summary>
    /// <param name="existing">
    /// The stored metadata of the node as read before, or <c>null</c> when the node is new. It is
    /// updated in place, so it stays the current state for the caller.
    /// </param>
    /// <param name="state">
    /// The new state. While its name is a placeholder, a name <paramref name="existing"/> borrowed from
    /// a related node is kept; a name it had from its own values is not.
    /// </param>
    /// <returns>The metadata of the instance after the event, as it will be stored.</returns>
    /// <remarks>
    /// An archived node keeps its vertex, marked archived, and its edges; the reads of the graph, the
    /// tables and the search leave out the node and every edge at it.
    /// </remarks>
    public InstanceMetaData StageNode(InstanceMetaData? existing, InstanceMetaData state);

    /// <summary>
    /// The archived instances of the given classifications a use case holds, the most recently archived first.
    /// </summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="classificationIds">The classifications, e.g. those the caller may read in a use case.</param>
    /// <param name="take">The most instances returned.</param>
    /// <param name="ct">Cancels the read.</param>
    public Task<IReadOnlyList<InstanceMetaData>> GetArchived(
        Guid useCaseId, IReadOnlyCollection<string> classificationIds, int take, CancellationToken ct = default);

    /// <summary>
    /// Stages renaming an instance, in both stores. Written by <see cref="FlushStaged"/>.
    /// </summary>
    /// <param name="instance">The metadata of the instance as read or staged before; its name is updated in place.</param>
    /// <param name="name">The new display name.</param>
    /// <remarks>
    /// Its own operation because a name can arrive long after the node does: a node with no name of
    /// its own borrows one from a node it turns out to be related to, and that is only known when
    /// the relation is drawn.
    /// </remarks>
    public void StageName(InstanceMetaData instance, string name);

    /// <summary>
    /// Stages that a use case holds an instance, or no longer holds it. The last one staged for the
    /// pair is written by <see cref="FlushStaged"/>.
    /// </summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="id">The ID of the instance.</param>
    /// <param name="holds">Whether the use case holds it.</param>
    /// <param name="generation">The generation it holds it in.</param>
    /// <exception cref="InvalidOperationException">The instance is staged for deleting and <paramref name="holds"/> is true.</exception>
    public void StageMembership(Guid useCaseId, string id, bool holds, long generation = 0);

    /// <summary>
    /// Stages that a use case holds a relation, or no longer holds it. The last one staged for the
    /// relation and use case is written by <see cref="FlushStaged"/>.
    /// </summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="subjectId">The ID of the subject.</param>
    /// <param name="predicateUri">The URI of the predicate.</param>
    /// <param name="objectId">The ID of the object.</param>
    /// <param name="holds">Whether the use case holds it.</param>
    /// <param name="generation">The generation it holds it in.</param>
    public void StageRelationMembership(Guid useCaseId, string subjectId, string predicateUri, string objectId, bool holds, long generation = 0);

    /// <summary>
    /// Stages a relation between two instances that exist or are staged, unless it is there already.
    /// Written by <see cref="FlushStaged"/>.
    /// </summary>
    /// <param name="subjectId">The ID of the subject instance.</param>
    /// <param name="objectId">The ID of the object instance.</param>
    /// <param name="predicateUri">The URI of the predicate.</param>
    public void StageRelation(string subjectId, string objectId, string predicateUri);

    /// <summary>
    /// Stages deleting an instance with all its relations, from both stores, together with what the
    /// use cases hold of it and of its relations, whether it exists or not. Written by <see cref="FlushStaged"/>.
    /// </summary>
    /// <param name="id">The GUID of the instance.</param>
    /// <exception cref="InvalidOperationException">The instance is staged for writing.</exception>
    public void StageDeleteInstance(string id);

    /// <summary>
    /// Stages deleting the relation of type <paramref name="predicateUri"/> between two instances,
    /// whether it exists or not. Written by <see cref="FlushStaged"/>.
    /// </summary>
    /// <param name="subjectId">The ID of the subject instance.</param>
    /// <param name="objectId">The ID of the object instance.</param>
    /// <param name="predicateUri">The URI of the predicate.</param>
    /// <exception cref="InvalidOperationException">The relation is staged for drawing.</exception>
    public void StageDeleteRelation(string subjectId, string objectId, string predicateUri);

    /// <summary>
    /// Writes everything staged: the metadata in one save and one delete, then the deleted edges
    /// and vertices, then the written vertices and edges, in a few traversals.
    /// </summary>
    /// <param name="ct">Cancels the write; what was written stays, and staging it again is harmless.</param>
    /// <remarks>
    /// What makes a batch of graph events cheap: one round trip per store for many events instead
    /// of two per event. The writes are upserts and the deletions are idempotent, so a flush that
    /// stopped halfway, or a batch that is applied again, leaves the same state as a single
    /// successful flush. Deletions are written first, so an instance or edge must not be staged for
    /// both: the caller flushes in between, and staging the second throws.
    /// </remarks>
    public Task FlushStaged(CancellationToken ct = default);

    /// <summary>Where the flushes of this repository spent their time, for the timing log of a batch.</summary>
    public FlushTimings FlushTimings { get; }

    /// <summary>
    /// Drops everything staged and not written yet, e.g. after a failed flush.
    /// </summary>
    public void DiscardStaged();
}

/// <summary>An instance deleted together with its classification.</summary>
/// <param name="Id">The GUID of the instance.</param>
/// <param name="UseCaseId">A use case that held it, or <c>null</c> if none did.</param>
public record DeletedInstance(string Id, Guid? UseCaseId);

/// <summary>A step of taking the instances out of a use case.</summary>
/// <param name="Removed">The instances the use case held and holds no longer.</param>
/// <param name="Deleted">Of them, those no other use case held, deleted from the graph.</param>
public record UseCaseRemoval(IReadOnlyList<string> Removed, IReadOnlyList<string> Deleted)
{
    /// <summary>Nothing left to take out.</summary>
    public static UseCaseRemoval None { get; } = new([], []);
}

/// <summary>A step of taking the relations out of a use case.</summary>
/// <param name="Removed">How many relations the use case held and holds no longer.</param>
/// <param name="Deleted">Of them, those no other use case holds, whose edges are deleted.</param>
public record RelationRemoval(int Removed, IReadOnlyList<(string SubjectId, string PredicateUri, string ObjectId)> Deleted);
