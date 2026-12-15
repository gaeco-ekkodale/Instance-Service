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
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Enums;

namespace Gaeco.Instance.Api.Services;

/// <summary>
/// Describes classifications for the lists and editors of the navigation view.
/// </summary>
public interface IClassificationSchemaService
{
    /// <summary>
    /// The schemas of the given classifications the caller may read; the others are left out.
    /// </summary>
    /// <param name="useCaseId">The use case the access rights are checked in.</param>
    /// <param name="classificationIds">The classifications.</param>
    /// <param name="token">The bearer token of the caller, for the caller's user groups.</param>
    /// <param name="ct">Cancels the read.</param>
    Task<List<ClassificationSchema>> GetSchemasAsync(Guid useCaseId, IReadOnlyCollection<string> classificationIds, string token, CancellationToken ct = default);
}

/// <inheritdoc/>
public class ClassificationSchemaService(
    IGuidelineReconstructionService reconstruction,
    IAccessRightsProvider accessRightsProvider,
    IUserGroupProvider userGroupProvider,
    IAccessRightHelper accessRightHelper) : IClassificationSchemaService
{
    /// <inheritdoc/>
    public async Task<List<ClassificationSchema>> GetSchemasAsync(Guid useCaseId, IReadOnlyCollection<string> classificationIds, string token, CancellationToken ct = default)
    {
        var ids = classificationIds.Where(id => !string.IsNullOrEmpty(id)).Distinct(StringComparer.Ordinal).ToList();
        if (ids.Count == 0)
            return [];

        var groupIds = await userGroupProvider.GetUserGroupIdsAsync(token, ct);
        var accessRights = await accessRightsProvider.GetAccessRightsAsync(useCaseId, groupIds, ids, ct);

        var schemas = new List<ClassificationSchema>();
        foreach (var classificationId in ids)
        {
            if (!accessRightHelper.CanGetMetadata(classificationId, groupIds, accessRights, useCaseId))
                continue;

            var classification = await reconstruction.GetClassificationAsync(classificationId, ct);
            if (classification is null)
                continue;

            var rights = accessRightHelper.GetFilteredAccessRights(classificationId, groupIds, accessRights, useCaseId).ToList();
            schemas.Add(new ClassificationSchema
            {
                ClassificationId = classificationId,
                Name = classification.Name ?? classificationId,
                CanCreate = accessRightHelper.CanCreate(classificationId, groupIds, accessRights, useCaseId),
                CanDelete = accessRightHelper.CanDelete(classificationId, groupIds, accessRights, useCaseId),
                Properties = Properties(classification, rights),
            });
        }

        return schemas;
    }

    /// <summary>The properties the rights let the caller read, in guideline order.</summary>
    private static List<SchemaProperty> Properties(ClassificationContent classification, List<AccessRight> rights)
    {
        var properties = new List<SchemaProperty>();
        foreach (var classificationProperty in classification.Properties ?? [])
        {
            var property = classificationProperty.Property;
            if (property?.Identifier is null)
                continue;

            var propertyRights = rights.Where(right => right.PropertyIdentifier == property.Identifier).ToList();
            var writable = propertyRights.Any(right => right.Right == PropertyRight.Write);
            if (!writable && !propertyRights.Any(right => right.Right == PropertyRight.Read))
                continue;

            var (min, max) = classificationProperty.Bounds();
            properties.Add(new SchemaProperty
            {
                Id = property.Identifier,
                Name = property.Name ?? property.Identifier,
                PropertySetName = classificationProperty.PropertySet?.Name ?? string.Empty,
                StorageType = property.ParsedStorageType(),
                PropertyType = property.ApiPropertyType(),
                EnumValues = classificationProperty.OfferedEnumItems()
                    .Values()
                    .Select(v => new MetadataPropertyEnumValue { Id = v.Key, Name = v.Value })
                    .ToList(),
                Min = min,
                Max = max,
                IsRequired = classificationProperty.IsRequired,
                IsWritable = writable && !classificationProperty.IsReadonly,
            });
        }

        return properties;
    }
}
