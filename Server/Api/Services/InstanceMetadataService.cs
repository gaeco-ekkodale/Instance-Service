// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Guideline.Contracts;
using Gaeco.Instance.Api.Dto;
using Gaeco.Instance.Api.Mapping;
using Gaeco.Instance.Api.Utilities;
using Gaeco.Instance.Api.Utilities.Provider;
using Gaeco.Instance.Infrastructure;
using Gaeco.Instance.Infrastructure.Exceptions;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace Gaeco.Instance.Api.Services;

/// <summary>
/// Reads the metadata of instances - the stored property values, resolved against the
/// classification of the instance and reduced to what the caller may see.
/// </summary>
/// <remarks>
/// Property values are looked up by <c>Property.Identifier</c>, the same key they were stored
/// under: names are not unique across classifications and can be edited, so reading by name
/// would miss the value the producer wrote.
/// </remarks>
public interface IInstanceMetadataService
{
    /// <summary>
    /// Gets the metadata of one instance.
    /// </summary>
    /// <param name="useCaseId">The use case the access rights are checked in.</param>
    /// <param name="instanceId">The ID of the instance.</param>
    /// <param name="token">The bearer token of the caller, for the caller's user groups.</param>
    /// <param name="ct">Cancels the read, e.g. when the caller is gone.</param>
    /// <exception cref="NotFoundException">The use case does not hold the instance.</exception>
    /// <exception cref="UnauthorizedAccessException">The caller may not read the metadata of the instance.</exception>
    Task<InstanceMetadataResult> GetMetadataAsync(Guid useCaseId, string instanceId, string token, CancellationToken ct = default);

    /// <summary>
    /// Gets the metadata of several instances. Instances the use case does not hold, and those the
    /// caller may not read, are left out.
    /// </summary>
    /// <param name="useCaseId">The use case the access rights are checked in.</param>
    /// <param name="instanceIds">The IDs of the instances.</param>
    /// <param name="token">The bearer token of the caller, for the caller's user groups.</param>
    /// <param name="ct">Cancels the read, e.g. when the caller is gone.</param>
    Task<List<InstanceMetadataResult>> GetMetadataAsync(Guid useCaseId, IEnumerable<string> instanceIds, string token, CancellationToken ct = default);
}

/// <summary>
/// The metadata of an instance as the caller may see it.
/// </summary>
public class InstanceMetadataResult
{
    /// <summary>The stored metadata of the instance.</summary>
    public InstanceMetaData Metadata { get; set; } = new();

    /// <summary>The properties of the classification the caller may see, with their stored values.</summary>
    public IEnumerable<MetadataProperty> MetadataProperties { get; set; } = [];

    /// <summary>The name of the classification of the instance.</summary>
    public string ClassificationName { get; set; } = string.Empty;
}

/// <inheritdoc/>
public class InstanceMetadataService(
    InstanceServiceDbContext context,
    IAccessRightsProvider accessRightsProvider,
    IAccessRightHelper accessRightHelper,
    IUserGroupProvider userGroupProvider,
    IGuidelineReconstructionService reconstruction) : IInstanceMetadataService
{
    /// <inheritdoc/>
    public async Task<InstanceMetadataResult> GetMetadataAsync(Guid useCaseId, string instanceId, string token, CancellationToken ct = default)
    {
        InstanceMetaData? metadata = await HeldIn(useCaseId)
            .Where(x => x.Id == instanceId)
            .FirstOrDefaultAsync(ct);

        if (metadata == null)
            throw new NotFoundException(typeof(InstanceMetaData), instanceId);

        var classificationId = metadata.ClassificationId;
        var groupIds = await userGroupProvider.GetUserGroupIdsAsync(token, ct);
        var accessRights = await accessRightsProvider.GetAccessRightsAsync(useCaseId, groupIds, [classificationId], ct);

        if (!accessRightHelper.CanGetMetadata(classificationId, groupIds, accessRights, useCaseId))
        {
            throw new UnauthorizedAccessException("You do not have permission to receive the metadata of this instance.");
        }

        var matchingClassification = await reconstruction.GetClassificationAsync(classificationId, ct);

        return new InstanceMetadataResult
        {
            Metadata = metadata,
            MetadataProperties = MetadataProperties(metadata, matchingClassification, accessRights, groupIds, useCaseId),
            ClassificationName = matchingClassification?.Name ?? string.Empty,
        };
    }

    /// <inheritdoc/>
    public async Task<List<InstanceMetadataResult>> GetMetadataAsync(Guid useCaseId, IEnumerable<string> instanceIds, string token, CancellationToken ct = default)
    {
        List<InstanceMetadataResult> instanceData = [];

        var groupIds = await userGroupProvider.GetUserGroupIdsAsync(token, ct);

        var ids = instanceIds.ToList();
        var distinctIds = ids.Distinct().ToList();
        var metadataById = await HeldIn(useCaseId)
            .Where(x => distinctIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, ct);

        // The rights on the classifications of these instances only.
        var accessRights = await accessRightsProvider.GetAccessRightsAsync(
            useCaseId, groupIds, metadataById.Values.Select(m => m.ClassificationId).Distinct().ToList(), ct);

        // The right and the classification depend on the classification only.
        var readable = new Dictionary<string, bool>();
        var classifications = new Dictionary<string, ClassificationContent?>();

        foreach (var instanceId in ids)
        {
            if (!metadataById.TryGetValue(instanceId, out var singleMetadata))
                continue;

            var classificationId = singleMetadata.ClassificationId;
            if (!readable.TryGetValue(classificationId, out var canGetMetadata))
                readable[classificationId] = canGetMetadata = accessRightHelper.CanGetMetadata(classificationId, groupIds, accessRights, useCaseId);

            if (!canGetMetadata)
                continue;

            if (!classifications.TryGetValue(classificationId, out var matchingClassification))
                classifications[classificationId] = matchingClassification = await reconstruction.GetClassificationAsync(classificationId, ct);

            instanceData.Add(new InstanceMetadataResult
            {
                Metadata = singleMetadata,
                MetadataProperties = MetadataProperties(singleMetadata, matchingClassification, accessRights, groupIds, useCaseId),
                ClassificationName = matchingClassification?.Name ?? string.Empty,
            });
        }

        return instanceData;
    }

    /// <summary>The metadata rows of the instances the state topic of the use case delivered.</summary>
    private IQueryable<InstanceMetaData> HeldIn(Guid useCaseId) =>
        context.InstanceMetadata
            .AsNoTracking()
            .Where(instance => context.InstanceMemberships.Any(member => member.InstanceId == instance.Id && member.UseCaseId == useCaseId));

    /// <summary>
    /// The properties of <paramref name="classification"/> the caller has a right on, each with the
    /// value stored for the instance (empty when it was not filled in yet). The values are stored for
    /// all use cases together; the rights decide which of them the caller sees.
    /// </summary>
    private List<MetadataProperty> MetadataProperties(
        InstanceMetaData metadata,
        ClassificationContent? classification,
        IEnumerable<AccessRight> accessRights,
        List<string> groupIds,
        Guid useCaseId)
    {
        var classificationId = metadata.ClassificationId;
        var filteredAccessRights = accessRightHelper.GetFilteredAccessRights(classificationId, groupIds, accessRights, useCaseId);

        List<MetadataProperty> metadataProperties = [];

        foreach (var classificationProperty in classification?.Properties ?? [])
        {
            var property = classificationProperty.Property;
            if (property?.Identifier == null) continue;

            var accessRight = accessRightHelper.FilterSingleAccessRight(classificationProperty, filteredAccessRights, classificationId, useCaseId, groupIds);

            if (accessRight != null)
            {
                // Use stored value if present; empty string for properties not yet filled in.
                metadata.Properties.TryGetValue(property.Identifier, out var storedValue);

                // All items, whatever the assignment preselects; only the classification endpoint
                // narrows them.
                var enumValues = property.EnumItems()
                    .Values()
                    .Select(v => new MetadataPropertyEnumValue { Id = v.Key, Name = v.Value })
                    .ToList();

                var (min, max) = classificationProperty.Bounds();

                metadataProperties.Add(new MetadataProperty
                {
                    Name = property.Name ?? string.Empty,
                    Value = storedValue ?? string.Empty,
                    Source = metadata.Sources.GetValueOrDefault(property.Identifier),
                    StorageType = property.ParsedStorageType(),
                    PropertyType = property.ApiPropertyType(),
                    EnumValues = enumValues,
                    Min = min,
                    Max = max,
                    PropertySetName = classificationProperty.PropertySet?.Name ?? string.Empty,
                    Id = accessRight.PropertyIdentifier ?? string.Empty,
                    IsReadOnly = accessRight.Right == PropertyRight.Read
                });
            }
        }

        return metadataProperties;
    }
}
