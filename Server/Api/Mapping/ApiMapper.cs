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
using Riok.Mapperly.Abstractions;

namespace Gaeco.Instance.Api.Mapping;

using Instance = Gaeco.Instance.Domain.Models.Instance;

/// <summary>
/// Source generated mappings between the REST DTOs, the application service models and the models.
/// </summary>
/// <remarks>
/// Replaces the former AutoMapper profiles and keeps their behaviour: collections are copied, a
/// <c>null</c> collection becomes an empty one, and a missing relation label stays <c>null</c>.
/// </remarks>
[Mapper(RequiredMappingStrategy = RequiredMappingStrategy.Target)]
public static partial class ApiMapper
{
    // ── Instances ────────────────────────────────────────────────────────────

    /// <summary>Maps the create body of the REST API to the command of the instance service.</summary>
    [MapProperty(nameof(Dto.Request.CreateInstance.Properties), nameof(CreateInstanceCommand.Properties), Use = nameof(CopyProperties))]
    public static partial CreateInstanceCommand ToCommand(this Dto.Request.CreateInstance source);

    /// <summary>Maps the optional initial relation of a create request.</summary>
    public static partial CreateInstanceCommand.CreateInstanceWithRelation ToCommand(
        this Dto.Request.CreateInstance.CreateInstanceWithRelation source);

    /// <summary>Maps the metadata of an instance, as the caller may see it, to the REST DTO.</summary>
    [MapProperty("Metadata.Id", nameof(Dto.Metadata.Id))]
    [MapProperty("Metadata.Name", nameof(Dto.Metadata.Name))]
    [MapProperty("Metadata.ClassificationId", nameof(Dto.Metadata.ClassificationId))]
    [MapProperty("Metadata.Version", nameof(Dto.Metadata.Version))]
    [MapProperty("Metadata.Status", nameof(Dto.Metadata.Status))]
    [MapProperty("Metadata.ArchivedAt", nameof(Dto.Metadata.ArchivedAt))]
    [MapProperty("Metadata.ArchivedBy", nameof(Dto.Metadata.ArchivedBy))]
    [MapProperty(nameof(InstanceMetadataResult.MetadataProperties), nameof(Dto.Metadata.Properties), Use = nameof(CopyMetadataProperties))]
    public static partial Dto.Metadata ToDto(this InstanceMetadataResult source);

    /// <summary>
    /// Maps an instance to its graph node DTO. Accessibility and the resolved names are not part of
    /// the instance; <see cref="GraphMapper"/> fills them in.
    /// </summary>
    [MapperIgnoreTarget(nameof(Dto.Instance.Accessibility))]
    [MapperIgnoreTarget(nameof(Dto.Instance.ClassificationName))]
    [MapperIgnoreTarget(nameof(Dto.Instance.GuidelineName))]
    public static partial Dto.Instance ToDto(this Instance source);

    // ── Relations ────────────────────────────────────────────────────────────

    /// <summary>Maps a relation to create. Labels are never sent by clients.</summary>
    [MapperIgnoreTarget(nameof(InstanceRelation.Label))]
    public static partial InstanceRelation ToModel(this Dto.Request.CreateRelation source);

    /// <summary>Maps the relations to create.</summary>
    public static List<InstanceRelation> ToModels(this IEnumerable<Dto.Request.CreateRelation>? source) =>
        source?.Select(ToModel).ToList() ?? [];

    /// <summary>Maps the relations to create to the commands of the relation service.</summary>
    public static List<RelationCommand> ToCommands(this IEnumerable<Dto.Request.CreateRelation>? source) =>
        source?.Select(relation => new RelationCommand(relation.SubjectId, relation.PredicateUri, relation.ObjectId, relation.SubjectVersion)).ToList() ?? [];

    /// <summary>Maps a relation to its read model. A label the ontology does not know stays <c>null</c>.</summary>
    [MapProperty(nameof(InstanceRelation.Label), nameof(Dto.InstanceRelation.Label), Use = nameof(KeepLabel))]
    public static partial Dto.InstanceRelation ToDto(this InstanceRelation source);

    /// <summary>
    /// Maps the initial relation of a create request to a relation of the created instance, given
    /// the ID the instance was created with. The direction is seen from the created instance.
    /// </summary>
    /// <param name="source">The initial relation.</param>
    /// <param name="createdId">The ID of the created instance.</param>
    public static InstanceRelation ToRelation(this CreateInstanceCommand.CreateInstanceWithRelation source, string createdId) => new()
    {
        SubjectId = source.Direction == Direction.From ? source.InstanceId : createdId,
        ObjectId = source.Direction == Direction.From ? createdId : source.InstanceId,
        PredicateUri = source.PredicateUri,
    };

    // ── Helpers ──────────────────────────────────────────────────────────────

    private static Dictionary<string, string> CopyProperties(Dictionary<string, string>? properties) =>
        properties is null ? [] : new Dictionary<string, string>(properties);

    private static IEnumerable<Dto.MetadataProperty> CopyMetadataProperties(IEnumerable<Dto.MetadataProperty>? properties) =>
        properties?.ToList() ?? [];

    private static string KeepLabel(string? label) => label!;
}
