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
using RelationOutcome = Gaeco.Instance.Api.Dto.RelationOutcome;
using RelationChangeKind = Gaeco.Instance.Api.Dto.RelationChangeKind;
using RelationSkipReason = Gaeco.Instance.Api.Dto.RelationSkipReason;
using Gaeco.Instance.Api.Utilities;
using Gaeco.Instance.Api.Utilities.Provider;
using Gaeco.Instance.Infrastructure.Exceptions;
using Gaeco.Instance.Domain.Repositories;
using Gaeco.Instance.Domain.Models;

namespace Gaeco.Instance.Api.Services;

using Instance = Gaeco.Instance.Domain.Models.Instance;

/// <summary>
/// A relation to assert, with the version of its subject the caller loaded.
/// </summary>
/// <param name="SubjectId">The node the relation starts at.</param>
/// <param name="PredicateUri">The canonical ontology property URI of the relation.</param>
/// <param name="ObjectId">The node the relation points at.</param>
/// <param name="SubjectVersion">The version of the subject the caller loaded; the stored one when <c>null</c>.</param>
public sealed record RelationCommand(string SubjectId, string PredicateUri, string ObjectId, long? SubjectVersion = null);

/// <summary>
/// Asserts and withdraws relations between instances on behalf of a caller. Every change is checked
/// against the caller's access rights and sent to the event router through the outbox, based on the
/// version of the subject.
/// </summary>
public interface IRelationService
{
    /// <summary>
    /// Asserts the relations the caller may create; the others are skipped.
    /// </summary>
    /// <param name="useCaseId">The use case the access rights are checked in.</param>
    /// <param name="relations">The relations to create.</param>
    /// <param name="token">The bearer token of the caller, for the caller's user groups.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <exception cref="NotFoundException">A subject or object has no metadata.</exception>
    /// <exception cref="ArgumentException">A relation connects an instance to itself.</exception>
    /// <exception cref="UnauthorizedAccessException">The caller may read neither end of a relation, or may create none of them.</exception>
    Task<GraphWriteResult> CreateAsync(Guid useCaseId, IEnumerable<RelationCommand> relations, string token, CancellationToken ct = default);

    /// <summary>
    /// Withdraws a relation, looked up among the relations of its subject.
    /// </summary>
    /// <param name="useCaseId">The use case the access rights are checked in.</param>
    /// <param name="subjectId">The ID of the subject of the relation.</param>
    /// <param name="objectId">The ID of the object of the relation.</param>
    /// <param name="predicateUri">The canonical ontology property URI identifying the relation.</param>
    /// <param name="subjectVersion">The version of the subject the caller loaded; the stored one when <c>null</c>.</param>
    /// <param name="token">The bearer token of the caller, for the caller's user groups.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <exception cref="NotFoundException">The subject or the relation does not exist.</exception>
    /// <exception cref="UnauthorizedAccessException">The caller may not delete the relation.</exception>
    Task<GraphWriteResult> DeleteAsync(
        Guid useCaseId, string subjectId, string objectId, string predicateUri, long? subjectVersion, string token, CancellationToken ct = default);

    /// <summary>
    /// Withdraws the relations of an instance the caller may delete; the others are kept.
    /// </summary>
    /// <param name="useCaseId">The use case the access rights are checked in.</param>
    /// <param name="instanceId">The ID of the instance.</param>
    /// <param name="version">The version of the instance the caller loaded; the stored one when <c>null</c>.</param>
    /// <param name="token">The bearer token of the caller, for the caller's user groups.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <exception cref="NotFoundException">The instance does not exist.</exception>
    Task<GraphWriteResult> DeleteAllAsync(Guid useCaseId, string instanceId, long? version, string token, CancellationToken ct = default);

    /// <summary>
    /// Removes and creates relations as one change batch and reports, per relation, whether it was
    /// sent. Each relation is checked on its own: both ends active in the use case, the caller's
    /// rights (<see cref="IAccessRightHelper.CanDeleteRelations"/>, <see cref="IAccessRightHelper.CanCreateRelations"/>),
    /// and for a removal that the use case holds the relation. The others are skipped with the reason,
    /// so a partly allowed request changes what it may and names the rest.
    /// </summary>
    /// <param name="useCaseId">The use case the access rights are checked in.</param>
    /// <param name="remove">The relations to remove.</param>
    /// <param name="create">The relations to create.</param>
    /// <param name="token">The bearer token of the caller, for the caller's user groups.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The outcomes, removals first, and what was sent; nothing when every change was skipped.</returns>
    Task<(IReadOnlyList<RelationOutcome> Outcomes, GraphWriteResult Result)> ApplyAsync(
        Guid useCaseId, IReadOnlyList<RelationCommand> remove, IReadOnlyList<RelationCommand> create, string token, CancellationToken ct = default);
}

/// <inheritdoc/>
public class RelationService(
    IInstanceRepository repository,
    IInstanceMetadataService metadata,
    IAccessRightsProvider accessRightsProvider,
    IUserGroupProvider userGroupProvider,
    IAccessRightHelper accessRightHelper,
    IGraphChangeWriter writer) : IRelationService
{
    /// <summary>Why a relation from <paramref name="instanceId"/> to itself is refused.</summary>
    public static string SelfRelationMessage(string instanceId) =>
        $"Instance {instanceId} cannot be related to itself.";

    /// <inheritdoc/>
    public async Task<GraphWriteResult> CreateAsync(
        Guid useCaseId, IEnumerable<RelationCommand> relations, string token, CancellationToken ct = default)
    {
        relations = relations.ToList();

        // The request validators answer this with a 400 already; this keeps every other caller out.
        var selfRelation = relations.FirstOrDefault(relation => relation.SubjectId == relation.ObjectId);
        if (selfRelation is not null)
            throw new ArgumentException(SelfRelationMessage(selfRelation.SubjectId));

        var groupIds = await userGroupProvider.GetUserGroupIdsAsync(token, ct);
        var actor = GraphActor.FromToken(token);
        var added = 0;

        // The ends of all relations in one read; those it leaves out are unknown or not readable.
        var ends = relations.SelectMany(relation => new[] { relation.SubjectId, relation.ObjectId }).Distinct().ToList();
        var readable = (await metadata.GetMetadataAsync(useCaseId, ends, token, ct))
            .ToDictionary(end => end.Metadata.Id, end => end.Metadata, StringComparer.Ordinal);

        // An end left out throws below, before its rights would be needed.
        var accessRights = await accessRightsProvider.GetAccessRightsAsync(
            useCaseId, groupIds, readable.Values.Select(end => end.ClassificationId).Distinct().ToList(), ct);

        async Task<InstanceMetaData> MetadataOf(string id) =>
            readable.TryGetValue(id, out var end)
                ? end
                // Throws why it was left out: not found, or not readable.
                : (await metadata.GetMetadataAsync(useCaseId, id, token, ct)).Metadata;

        foreach (var relation in relations)
        {
            var subject = await MetadataOf(relation.SubjectId);
            var target = await MetadataOf(relation.ObjectId);

            // Skipped rather than refused, so the others of the request still go through.
            if (!accessRightHelper.CanCreateRelations(subject.ClassificationId, target.ClassificationId, groupIds, accessRights, useCaseId))
                continue;

            writer.UpsertRelation(useCaseId, actor,
                new GraphRelation(relation.SubjectId, relation.PredicateUri, relation.ObjectId),
                relation.SubjectVersion ?? subject.Version);
            added++;
        }

        if (added == 0)
            throw new UnauthorizedAccessException("You do not have permission to create any of the selected relations.");

        return await writer.SaveAsync(ct);
    }

    /// <inheritdoc/>
    public async Task<GraphWriteResult> DeleteAsync(
        Guid useCaseId, string subjectId, string objectId, string predicateUri, long? subjectVersion, string token, CancellationToken ct = default)
    {
        // The subject comes with its own relations, so the one to delete is looked up among those
        // instead of in the whole graph.
        var subject = await InstanceOf(useCaseId, subjectId, ct);

        var groupIds = await userGroupProvider.GetUserGroupIdsAsync(token, ct);

        var existing = subject.Relations.FirstOrDefault(relation =>
            relation.SubjectId == subjectId && relation.PredicateUri == predicateUri && relation.ObjectId == objectId)
            ?? throw new NotFoundException("A relation with the given parameters doesn't exist.");
        if ((await repository.HeldBy(useCaseId, [objectId], ct)).Count == 0)
            throw new NotFoundException("A relation with the given parameters doesn't exist.");

        // Only the classification of the other end is needed, and its metadata row holds it.
        var other = await repository.GetMetadata(existing.ObjectId, ct)
            ?? throw new Exception("No metadata found for existing objectId.");

        var accessRights = await accessRightsProvider.GetAccessRightsAsync(
            useCaseId, groupIds, [subject.ClassificationId, other.ClassificationId], ct);
        if (!accessRightHelper.CanDeleteRelations(subject.ClassificationId, other.ClassificationId, groupIds, accessRights, useCaseId))
            throw new UnauthorizedAccessException("The user is not allowed to delete the requested relation.");

        writer.DeleteRelation(useCaseId, GraphActor.FromToken(token),
            new GraphRelation(subjectId, predicateUri, objectId), subjectVersion ?? subject.Version);

        return await writer.SaveAsync(ct);
    }

    /// <inheritdoc/>
    public async Task<GraphWriteResult> DeleteAllAsync(
        Guid useCaseId, string instanceId, long? version, string token, CancellationToken ct = default)
    {
        // The instance comes with its own relations, so they are taken from it instead of being
        // searched for in the whole graph.
        var instance = await InstanceOf(useCaseId, instanceId, ct);

        var groupIds = await userGroupProvider.GetUserGroupIdsAsync(token, ct);
        var actor = GraphActor.FromToken(token);

        // The relations of the use case: those to instances it holds.
        var held = await repository.HeldBy(useCaseId,
            instance.Relations.SelectMany(relation => new[] { relation.SubjectId, relation.ObjectId }).ToHashSet(StringComparer.Ordinal), ct);

        // A neighbour linked by several predicates is looked up once.
        var others = new Dictionary<string, InstanceMetaData?>(StringComparer.Ordinal);
        var added = 0;

        // An edge from the instance to itself is reported once per end.
        foreach (var relation in instance.Relations.Distinct())
        {
            var otherId = relation.SubjectId == instanceId ? relation.ObjectId : relation.SubjectId;
            if (!held.Contains(otherId))
                continue;

            if (!others.TryGetValue(otherId, out var other))
                others[otherId] = other = await repository.GetMetadata(otherId, ct);

            if (other is null)
                continue;

            // The rights on both classifications; the provider reads each pair once per request.
            var accessRights = await accessRightsProvider.GetAccessRightsAsync(
                useCaseId, groupIds, [instance.ClassificationId, other.ClassificationId], ct);
            if (!accessRightHelper.CanDeleteRelations(instance.ClassificationId, other.ClassificationId, groupIds, accessRights, useCaseId))
                continue;

            var basedOn = relation.SubjectId == instanceId ? version ?? instance.Version : other.Version;
            writer.DeleteRelation(useCaseId, actor,
                new GraphRelation(relation.SubjectId, relation.PredicateUri, relation.ObjectId), basedOn);
            added++;
        }

        // Nothing is sent when the user was allowed to delete none of the relations.
        if (added == 0)
            return GraphWriteResult.Unchanged;

        return await writer.SaveAsync(ct);
    }

    /// <inheritdoc/>
    public async Task<(IReadOnlyList<RelationOutcome> Outcomes, GraphWriteResult Result)> ApplyAsync(
        Guid useCaseId, IReadOnlyList<RelationCommand> remove, IReadOnlyList<RelationCommand> create, string token, CancellationToken ct = default)
    {
        var groupIds = await userGroupProvider.GetUserGroupIdsAsync(token, ct);
        var actor = GraphActor.FromToken(token);

        // The ends of every relation in two reads: those the use case holds, then their rows.
        var ends = remove.Concat(create).SelectMany(relation => new[] { relation.SubjectId, relation.ObjectId }).ToHashSet(StringComparer.Ordinal);
        var held = await repository.HeldBy(useCaseId, ends, ct);
        var active = (await repository.GetMetadataWithoutValues(held.ToList(), ct))
            .Where(entry => !entry.Value.IsArchived)
            .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);

        var accessRights = await accessRightsProvider.GetAccessRightsAsync(
            useCaseId, groupIds, active.Values.Select(end => end.ClassificationId).Distinct().ToList(), ct);

        // A relation to remove has to be one the use case holds.
        var removable = (await repository.GetRelationMemberships(
                remove.Select(relation => (relation.SubjectId, relation.PredicateUri, relation.ObjectId)).ToList(), ct))
            .Where(membership => membership.UseCaseId == useCaseId)
            .Select(membership => (membership.SubjectId, membership.PredicateUri, membership.ObjectId))
            .ToHashSet();

        var outcomes = new List<RelationOutcome>();
        RelationSkipReason Check(RelationCommand relation, bool removing)
        {
            if (relation.SubjectId == relation.ObjectId)
                return RelationSkipReason.Invalid;
            if (!active.TryGetValue(relation.SubjectId, out var subject) || !active.TryGetValue(relation.ObjectId, out var target))
                return RelationSkipReason.NotFound;
            if (removing && !removable.Contains((relation.SubjectId, relation.PredicateUri, relation.ObjectId)))
                return RelationSkipReason.NotFound;

            var allowed = removing
                ? accessRightHelper.CanDeleteRelations(subject.ClassificationId, target.ClassificationId, groupIds, accessRights, useCaseId)
                : accessRightHelper.CanCreateRelations(subject.ClassificationId, target.ClassificationId, groupIds, accessRights, useCaseId);
            return allowed ? RelationSkipReason.None : RelationSkipReason.Forbidden;
        }

        // Removals first, so a relation can move to another target within one batch.
        foreach (var relation in remove)
        {
            var reason = Check(relation, removing: true);
            if (reason != RelationSkipReason.None)
            {
                outcomes.Add(RelationOutcome.Skipped(RelationChangeKind.Remove, relation, reason));
                continue;
            }

            writer.DeleteRelation(useCaseId, actor,
                new GraphRelation(relation.SubjectId, relation.PredicateUri, relation.ObjectId),
                relation.SubjectVersion ?? active[relation.SubjectId].Version);
            outcomes.Add(RelationOutcome.Sent(RelationChangeKind.Remove, relation));
        }

        foreach (var relation in create)
        {
            var reason = Check(relation, removing: false);
            if (reason != RelationSkipReason.None)
            {
                outcomes.Add(RelationOutcome.Skipped(RelationChangeKind.Create, relation, reason));
                continue;
            }

            writer.UpsertRelation(useCaseId, actor,
                new GraphRelation(relation.SubjectId, relation.PredicateUri, relation.ObjectId),
                relation.SubjectVersion ?? active[relation.SubjectId].Version);
            outcomes.Add(RelationOutcome.Sent(RelationChangeKind.Create, relation));
        }

        return (outcomes, await writer.SaveAsync(ct));
    }

    /// <summary>An instance the use case holds, with its relations.</summary>
    /// <exception cref="NotFoundException">The use case does not hold the instance.</exception>
    private async Task<Instance> InstanceOf(Guid useCaseId, string instanceId, CancellationToken ct)
    {
        if ((await repository.HeldBy(useCaseId, [instanceId], ct)).Count == 0)
            throw new NotFoundException(typeof(Instance), instanceId);

        return await repository.GetInstance(instanceId, ct)
            ?? throw new NotFoundException(typeof(Instance), instanceId);
    }
}
