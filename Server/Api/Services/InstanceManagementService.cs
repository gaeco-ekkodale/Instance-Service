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
using Gaeco.Instance.Api.Mapping;
using Gaeco.Instance.Api.Options;
using Gaeco.Instance.Api.Utilities;
using Gaeco.Instance.Api.Utilities.Provider;
using Gaeco.Instance.Infrastructure.Exceptions;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Enums;
using Gaeco.Instance.Domain.Repositories;
using Microsoft.Extensions.Options;

namespace Gaeco.Instance.Api.Services;

/// <summary>
/// Creates, updates, deletes and restores instances on behalf of a caller. Every change is checked
/// against the caller's access rights and recorded for the event router in the outbox; the graph
/// follows once the router handled it. New nodes are sent without <c>BasedOn</c>, as their source;
/// every other change with the version the caller loaded.
/// </summary>
public interface IInstanceManagementService
{
    /// <summary>
    /// Creates an instance, and its initial relation if the command has one.
    /// </summary>
    /// <param name="useCaseId">The use case the access rights are checked in.</param>
    /// <param name="command">What to create.</param>
    /// <param name="token">The bearer token of the caller, for the caller's user groups.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The event IDs of the changes, with the ID of the new instance.</returns>
    /// <exception cref="UnauthorizedAccessException">The caller may not create instances of the classification, or not relate one to the other end of the initial relation.</exception>
    /// <exception cref="NotFoundException">The other end of the initial relation does not exist.</exception>
    Task<GraphWriteResult> CreateAsync(Guid useCaseId, CreateInstanceCommand command, string token, CancellationToken ct = default);

    /// <summary>
    /// Writes the given values the caller may write, based on the version the caller loaded.
    /// Properties that are not part of the classification are skipped.
    /// </summary>
    /// <param name="useCaseId">The use case the access rights are checked in.</param>
    /// <param name="command">What to update.</param>
    /// <param name="token">The bearer token of the caller, for the caller's user groups.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <exception cref="InvalidOperationException">The classification of the instance is not available to the caller.</exception>
    /// <exception cref="UnauthorizedAccessException">The caller has no write right on the classification, or values were given but the caller may write none of them.</exception>
    Task<GraphWriteResult> UpdateAsync(Guid useCaseId, UpdateInstanceCommand command, string token, CancellationToken ct = default);

    /// <summary>
    /// Writes the given values of several instances, as <see cref="UpdateAsync"/> does for one, as one
    /// change batch: the event router applies all of them or none.
    /// </summary>
    /// <param name="useCaseId">The use case the access rights are checked in.</param>
    /// <param name="commands">What to update, one per instance.</param>
    /// <param name="token">The bearer token of the caller, for the caller's user groups.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <exception cref="UnauthorizedAccessException">The caller may not update one of the instances; nothing is recorded.</exception>
    Task<GraphWriteResult> UpdateAllAsync(Guid useCaseId, IReadOnlyList<UpdateInstanceCommand> commands, string token, CancellationToken ct = default);

    /// <summary>
    /// Deletes an instance (<see cref="NodeDeleted"/>): withdraws that this service knows it, and its
    /// values of it. The event router deletes it for good, with its relations, once no source knows it
    /// any more; while another source still does, e.g. an import, the instance stays.
    /// </summary>
    /// <param name="useCaseId">The use case the access rights are checked in.</param>
    /// <param name="instance">
    /// The instance as the caller reads it: the rights are checked against its classification, and
    /// its read-only values must be empty.
    /// </param>
    /// <param name="token">The bearer token of the caller, for the caller's user groups.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The event id, and the other sources of the instance's values (<see cref="GraphWriteResult.OtherSources"/>).</returns>
    /// <exception cref="UnauthorizedAccessException">The caller may not delete the instance, or a read-only property has a value.</exception>
    Task<GraphWriteResult> DeleteAsync(Guid useCaseId, InstanceMetadataResult instance, string token, CancellationToken ct = default);

    /// <summary>
    /// Deletes several instances, as <see cref="DeleteAsync"/> does one, as one change batch: the
    /// event router applies all of them or none.
    /// </summary>
    /// <param name="useCaseId">The use case the access rights are checked in.</param>
    /// <param name="instances">The instances as the caller reads them.</param>
    /// <param name="token">The bearer token of the caller, for the caller's user groups.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <exception cref="UnauthorizedAccessException">The caller may not delete one of the instances; nothing is recorded.</exception>
    Task<GraphWriteResult> DeleteAllAsync(Guid useCaseId, IReadOnlyList<InstanceMetadataResult> instances, string token, CancellationToken ct = default);

    /// <summary>
    /// Makes an archived instance active again (<c>Status: Active</c>). The event router restores it
    /// only if this service archived it; otherwise it keeps an open conflict. A node its sources
    /// withdrew comes back once a source delivers it again. This service does not archive.
    /// </summary>
    /// <param name="useCaseId">The use case the access rights are checked in.</param>
    /// <param name="instance">The instance as the caller reads it.</param>
    /// <param name="basedOn">The version the caller loaded; the stored one when <c>null</c>.</param>
    /// <param name="token">The bearer token of the caller, for the caller's user groups.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <exception cref="UnauthorizedAccessException">The caller may not restore the instance.</exception>
    Task<GraphWriteResult> RestoreAsync(Guid useCaseId, InstanceMetadataResult instance, long? basedOn, string token, CancellationToken ct = default);
}

/// <summary>
/// An instance to create.
/// </summary>
public class CreateInstanceCommand
{
    /// <summary>The name of the instance, written to the name property of the classification if it has one.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The classification of the instance.</summary>
    public string ClassificationId { get; set; } = string.Empty;

    /// <summary>The property values, keyed by the ID or the name of the guideline property.</summary>
    public Dictionary<string, string> Properties { get; set; } = [];

    /// <summary>An optional initial relation of the instance.</summary>
    public CreateInstanceWithRelation? Relation { get; set; }

    /// <summary>
    /// The initial relation of an instance to create.
    /// </summary>
    public class CreateInstanceWithRelation
    {
        /// <summary>The canonical ontology property URI identifying the relation.</summary>
        public string PredicateUri { get; set; } = string.Empty;

        /// <summary>The ID of the other instance of the relation.</summary>
        public string InstanceId { get; set; } = string.Empty;

        /// <summary>The direction, seen from the instance to create.</summary>
        public Direction Direction { get; set; } = Direction.From;

        /// <summary>The version of the other instance the caller loaded, used when it is the subject.</summary>
        public long? Version { get; set; }
    }
}

/// <summary>
/// An update of an instance.
/// </summary>
public class UpdateInstanceCommand
{
    /// <summary>The instance as read before the update.</summary>
    public InstanceMetaData Instance { get; set; } = new();

    /// <summary>The new name, or <c>null</c> to leave it. Written to the name property of the classification.</summary>
    public string? Name { get; set; }

    /// <summary>
    /// The values that changed, keyed by the name or the ID of the property. An empty value clears
    /// the property. Values that did not change are left out, or they count as an edit.
    /// </summary>
    public Dictionary<string, string> Properties { get; set; } = [];

    /// <summary>The version the caller loaded; the stored one when <c>null</c>.</summary>
    public long? BasedOn { get; set; }
}

/// <inheritdoc/>
public class InstanceManagementService(
    ILogger<InstanceManagementService> logger,
    IInstanceRepository repository,
    IClassificationService classifications,
    IAccessRightsProvider accessRightsProvider,
    IUserGroupProvider userGroupProvider,
    IAccessRightHelper accessRightHelper,
    IGraphChangeWriter writer,
    IOptions<KafkaOptions> kafka) : IInstanceManagementService
{
    /// <inheritdoc/>
    public async Task<GraphWriteResult> CreateAsync(Guid useCaseId, CreateInstanceCommand command, string token, CancellationToken ct = default)
    {
        var groupIds = await userGroupProvider.GetUserGroupIdsAsync(token, ct);
        var accessRights = await accessRightsProvider.GetAccessRightsAsync(useCaseId, groupIds, [command.ClassificationId], ct);

        if (!accessRightHelper.CanCreate(command.ClassificationId, groupIds, accessRights, useCaseId))
            throw new UnauthorizedAccessException("You do not have permission to create instances of this type.");

        // The other end of the initial relation is checked as the relation endpoints check theirs,
        // before anything is recorded.
        InstanceMetaData? other = null;
        if (command.Relation is not null)
        {
            other = await repository.GetMetadata(command.Relation.InstanceId, ct);
            if (other is null || (await repository.HeldBy(useCaseId, [other.Id], ct)).Count == 0)
                throw new NotFoundException(typeof(InstanceMetaData), command.Relation.InstanceId);

            var relationRights = await accessRightsProvider.GetAccessRightsAsync(
                useCaseId, groupIds, [command.ClassificationId, other.ClassificationId], ct);
            if (!accessRightHelper.CanCreateRelations(command.ClassificationId, other.ClassificationId, groupIds, relationRights, useCaseId))
                throw new UnauthorizedAccessException("You do not have permission to relate an instance of this type to the given instance.");
        }

        var classification = await classifications.GetClassificationAsync(useCaseId, command.ClassificationId, token, ct);
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (key, value) in command.Properties)
        {
            if (FindProperty(classification, key) is { } property)
                values[property.Id] = NullIfEmpty(value);
            else
                logger.LogWarning("Property '{PropertyKey}' is not part of classification {ClassificationId}. It is not written.", key, command.ClassificationId);
        }

        if (NameProperty(classification) is { } nameProperty && !string.IsNullOrWhiteSpace(command.Name))
            values.TryAdd(nameProperty.Id, command.Name.Trim());

        var id = Guid.NewGuid().ToString();
        var actor = GraphActor.FromToken(token);

        // A new node has no version to base on: the service creates it as a source.
        writer.UpsertNode(useCaseId, actor, id, command.ClassificationId, values, basedOn: null);

        if (command.Relation is not null && other is not null)
        {
            var relation = command.Relation.ToRelation(id);

            // The new node has no history to conflict with; an existing subject does.
            long? basedOn = null;
            if (relation.SubjectId != id)
                basedOn = command.Relation.Version ?? other.Version;

            writer.UpsertRelation(useCaseId, actor,
                new GraphRelation(relation.SubjectId, relation.PredicateUri, relation.ObjectId), basedOn);
        }

        var result = await writer.SaveAsync(ct);
        return result with { Id = id };
    }

    /// <inheritdoc/>
    public Task<GraphWriteResult> UpdateAsync(Guid useCaseId, UpdateInstanceCommand command, string token, CancellationToken ct = default) =>
        UpdateAllAsync(useCaseId, [command], token, ct);

    /// <inheritdoc/>
    public async Task<GraphWriteResult> UpdateAllAsync(Guid useCaseId, IReadOnlyList<UpdateInstanceCommand> commands, string token, CancellationToken ct = default)
    {
        var groupIds = await userGroupProvider.GetUserGroupIdsAsync(token, ct);
        var actor = GraphActor.FromToken(token);
        foreach (var command in commands)
            await AddUpdateAsync(useCaseId, command, groupIds, actor, token, ct);

        return await writer.SaveAsync(ct);
    }

    /// <summary>Adds the update of one instance to the writer, if it changes anything.</summary>
    private async Task AddUpdateAsync(
        Guid useCaseId, UpdateInstanceCommand command, List<string> groupIds, GraphActor actor, string token, CancellationToken ct)
    {
        var instance = command.Instance;
        var classificationId = instance.ClassificationId;
        var accessRights = await accessRightsProvider.GetAccessRightsAsync(useCaseId, groupIds, [classificationId], ct);

        // The name is a value like any other, so an update takes a write right on the classification.
        if (!accessRightHelper.HasWrite(classificationId, groupIds, accessRights, useCaseId))
            throw new UnauthorizedAccessException("You do not have permission to update instances of this type.");

        var classification = await classifications.GetClassificationAsync(useCaseId, classificationId, token, ct);

        var changes = new Dictionary<string, string>(command.Properties);
        if (command.Name is { } name && name.Trim() != instance.Name && NameProperty(classification) is { } nameProperty)
            changes.TryAdd(nameProperty.Id, name.Trim());

        var set = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (key, value) in changes)
        {
            // The key may arrive as either the property's name or its identifier, depending on the
            // caller; what is sent is always the identifier.
            var property = FindProperty(classification, key);
            if (property is null)
            {
                logger.LogWarning(
                    "Property '{PropertyKey}' is not part of classification {ClassificationId}. It is not updated.",
                    key, classificationId);
                continue;
            }

            if (accessRightHelper.CanUpdate(classificationId, groupIds, accessRights, useCaseId, property.Id))
                set[property.Id] = NullIfEmpty(value);
        }

        if (command.Properties.Count > 0 && set.Count == 0)
            throw new UnauthorizedAccessException("You do not have permission to update any properties of this instance.");

        if (set.Count > 0)
            writer.UpsertNode(useCaseId, actor, instance.Id, classificationId, set, command.BasedOn ?? instance.Version);
    }

    /// <inheritdoc/>
    public Task<GraphWriteResult> DeleteAsync(
        Guid useCaseId, InstanceMetadataResult instance, string token, CancellationToken ct = default) =>
        DeleteAllAsync(useCaseId, [instance], token, ct);

    /// <inheritdoc/>
    public async Task<GraphWriteResult> DeleteAllAsync(
        Guid useCaseId, IReadOnlyList<InstanceMetadataResult> instances, string token, CancellationToken ct = default)
    {
        // The resolved metadata tells the classification the rights are checked against, and the
        // read-only values: instance.Properties uses property names as keys, while AccessRight uses
        // property IDs - the metadata already resolves this mapping.
        await DemandDeleteRight(useCaseId, instances, token, ct);
        if (instances.FirstOrDefault(i => i.MetadataProperties.Any(p => p.IsReadOnly && !string.IsNullOrEmpty(p.Value))) is { } readOnly)
            throw new UnauthorizedAccessException($"Cannot delete instance {readOnly.Metadata.Id}: read-only properties contain data.");

        // A withdrawal is not based on a version: it takes back only what this service said.
        var actor = GraphActor.FromToken(token);
        foreach (var instance in instances)
            writer.DeleteNode(useCaseId, actor, instance.Metadata.Id);

        var result = await writer.SaveAsync(ct);
        return result with { OtherSources = OtherSources(instances) };
    }

    /// <summary>
    /// By instance, the effective sources other than this service that set its values, e.g.
    /// <c>app-excel-importer/Rooms.xlsx</c>; only instances with any. Such a source likely still knows the
    /// instance, which then stays.
    /// </summary>
    private Dictionary<string, IReadOnlyList<string>> OtherSources(IEnumerable<InstanceMetadataResult> instances)
    {
        var module = kafka.Value.Module;
        var others = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var instance in instances)
        {
            var sources = instance.Metadata.Sources.Values
                .Where(source => source != module && !source.StartsWith(module + "/", StringComparison.Ordinal))
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .ToList();
            if (sources.Count > 0)
                others[instance.Metadata.Id] = sources;
        }

        return others;
    }

    /// <inheritdoc/>
    public async Task<GraphWriteResult> RestoreAsync(
        Guid useCaseId, InstanceMetadataResult instance, long? basedOn, string token, CancellationToken ct = default)
    {
        await DemandDeleteRight(useCaseId, [instance], token, ct);

        writer.UpsertNode(useCaseId, GraphActor.FromToken(token), instance.Metadata.Id, instance.Metadata.ClassificationId, values: null,
            basedOn ?? instance.Metadata.Version, NodeStatus.Active);

        return await writer.SaveAsync(ct);
    }

    /// <summary>Deleting and restoring take the right to delete, on the classification of every instance.</summary>
    private async Task DemandDeleteRight(Guid useCaseId, IEnumerable<InstanceMetadataResult> instances, string token, CancellationToken ct)
    {
        var classifications = instances.Select(i => i.Metadata.ClassificationId).Distinct(StringComparer.Ordinal).ToList();
        var groupIds = await userGroupProvider.GetUserGroupIdsAsync(token, ct);
        var accessRights = await accessRightsProvider.GetAccessRightsAsync(useCaseId, groupIds, classifications, ct);

        if (!classifications.All(classification => accessRightHelper.CanDelete(classification, groupIds, accessRights, useCaseId)))
            throw new UnauthorizedAccessException("You do not have permission to delete or restore this instance.");
    }

    /// <summary>The property of the classification with this name or ID.</summary>
    private static Property? FindProperty(Classification classification, string key) =>
        classification.PropertySets
            .SelectMany(set => set.Properties)
            .FirstOrDefault(p => p.Name.Equals(key, StringComparison.OrdinalIgnoreCase) || p.Id.Equals(key, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The property the name of an instance is read from (<see cref="InstanceNaming"/>), if the
    /// classification has one. The name is not stored apart from the values.
    /// </summary>
    private static Property? NameProperty(Classification classification) =>
        classification.PropertySets
            .SelectMany(set => set.Properties)
            .OrderBy(p => p.Id, StringComparer.Ordinal)
            .FirstOrDefault(p => InstanceNaming.IsNameProperty(p.Id));

    /// <summary>An emptied field is sent as explicitly empty, not as a withdrawn value.</summary>
    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;
}
