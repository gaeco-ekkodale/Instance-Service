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
using Gaeco.Instance.Api.Mapping;
using Gaeco.Instance.Api.Utilities;
using Gaeco.Instance.Api.Utilities.Provider;
using Gaeco.Instance.Domain.Repositories;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Enums;

namespace Gaeco.Instance.Api.Services;

/// <summary>
/// Reads the classifications of a use case, reduced to what the caller may see.
/// </summary>
public interface IClassificationService
{
    /// <summary>
    /// Gets a classification with its property sets and properties, each with the right the caller
    /// has on it.
    /// </summary>
    /// <param name="useCaseId">The use case the access rights are checked in.</param>
    /// <param name="classificationId">The ID of the classification, URL encoded or not.</param>
    /// <param name="token">The bearer token of the caller, for the caller's user groups.</param>
    /// <param name="ct">Cancels the read, e.g. when the caller is gone.</param>
    /// <exception cref="InvalidOperationException">
    /// The classification does not exist or the caller has no right on it. Answered with a 500, as
    /// before; the mediator refused the empty response the same way.
    /// </exception>
    Task<Classification> GetClassificationAsync(Guid useCaseId, string classificationId, string token, CancellationToken ct = default);

    /// <summary>
    /// Gets the classifications of a use case (ID and name), scoped by the access rights of the use
    /// case and resolved against the cached classification summaries.
    /// </summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="ct">Cancels the read, e.g. when the caller is gone.</param>
    Task<ClassificationsListSet> GetClassificationsAsync(Guid useCaseId, CancellationToken ct = default);

    /// <summary>
    /// Gets the classifications of a use case the caller may write, with the name of their guideline.
    /// </summary>
    /// <param name="useCaseId">The use case the access rights are checked in.</param>
    /// <param name="token">The bearer token of the caller, for the caller's user groups.</param>
    /// <param name="ct">Cancels the read, e.g. when the caller is gone.</param>
    /// <exception cref="ArgumentException">The token is missing.</exception>
    /// <exception cref="InvalidOperationException">The user groups or the access rights could not be read.</exception>
    Task<ClassificationsListSet> GetWritableClassificationsAsync(Guid useCaseId, string token, CancellationToken ct = default);
}

/// <inheritdoc/>
public class ClassificationService(
    ILogger<ClassificationService> logger,
    IGuidelineReconstructionService reconstruction,
    IAccessRightsProvider accessRightsProvider,
    IUserGroupProvider userGroupProvider,
    IAccessRightHelper accessRightHelper) : IClassificationService
{
    /// <inheritdoc/>
    public async Task<Classification> GetClassificationAsync(Guid useCaseId, string classificationId, string token, CancellationToken ct = default) =>
        await FindClassificationAsync(useCaseId, classificationId, token, ct)
        ?? throw new InvalidOperationException(
            $"The classification '{classificationId}' does not exist or is not accessible in use case '{useCaseId}'.");

    /// <inheritdoc/>
    public async Task<ClassificationsListSet> GetClassificationsAsync(Guid useCaseId, CancellationToken ct = default)
    {
        try
        {
            // Every classification with a right in the use case, counted in the database.
            var accessibilities = await accessRightsProvider.GetUseCaseAccessibilitiesAsync(useCaseId, ct);
            var names = await reconstruction.GetClassificationNamesAsync(ct);

            var classificationList = accessibilities.Keys
                .Where(id => !string.IsNullOrEmpty(id))
                .Order(StringComparer.Ordinal)
                .Select(id => new ClassificationList
                {
                    Id = id,
                    Name = names.TryGetValue(id, out var name) ? name : id
                })
                .ToList();

            return new ClassificationsListSet
            {
                Classifications = classificationList
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "An unexpected error occurred while fetching classifications.");
            throw;
        }
    }

    /// <inheritdoc/>
    public async Task<ClassificationsListSet> GetWritableClassificationsAsync(Guid useCaseId, string token, CancellationToken ct = default)
    {
        try
        {
            if (string.IsNullOrEmpty(token))
            {
                throw new ArgumentException("Token is required", nameof(token));
            }

            var groupIds = await GetUserGroupIdsAsync(token, ct);
            var accessibilities = await GetAccessibilitiesAsync(useCaseId, groupIds, ct);

            // GuidelineName lets the UI disambiguate same-named classifications.
            var summaries = await reconstruction.GetClassificationSummariesAsync(ct);

            var filteredClassifications = FilterClassificationsByAccess(summaries, accessibilities);

            logger.LogInformation("Successfully processed {FilteredCount} classifications from {TotalCount} total",
                filteredClassifications.Count, summaries.Count);

            return new ClassificationsListSet
            {
                Classifications = filteredClassifications
            };
        }
        catch (ArgumentException ex)
        {
            logger.LogWarning(ex, "Invalid request parameters for GetClassificationsFiltered");
            throw;
        }
        catch (InvalidOperationException ex)
        {
            logger.LogError(ex, "Operation failed while processing GetClassificationsFiltered request");
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Unexpected error processing GetClassificationsFiltered request");
            throw new InvalidOperationException("An unexpected error occurred while processing the request", ex);
        }
    }

    /// <summary>
    /// The classification with the rights of the caller, or <c>null</c> when it does not exist or the
    /// caller has no right on it.
    /// </summary>
    private async Task<Classification?> FindClassificationAsync(Guid useCaseId, string classificationId, string token, CancellationToken ct)
    {
        try
        {
            // Fetch required data
            var userGroups = await userGroupProvider.GetUserGroupIdsAsync(token, ct);

            // Reconstruct only the requested classification (with its properties) — not the whole guideline.
            var decodedId = Uri.UnescapeDataString(classificationId);
            var matchingClassification = await reconstruction.GetClassificationAsync(decodedId, ct);

            if (matchingClassification == null)
            {
                return null;
            }

            // The rights on this classification only.
            var accessRights = await accessRightsProvider.GetAccessRightsAsync(
                useCaseId, userGroups, [decodedId, matchingClassification.Identifier!], ct);

            // Check if the user has access to this classification
            if (!accessRightHelper.HasAccessibility(matchingClassification.Identifier!, userGroups, accessRights, useCaseId))
            {
                return null;
            }

            var propertySets = PropertySetGroups(matchingClassification.Properties ?? [])
                .Select(g => MapPropertySet(g.PropertySet, g.Properties, accessRights, decodedId, useCaseId, userGroups))
                .ToList();

            return new Classification
            {
                Id = matchingClassification.Identifier!,
                Name = matchingClassification.Name ?? string.Empty,
                Right = GetClassificationRight(propertySets.Select(ps => ps.Right)),
                PropertySets = propertySets
            };
        }
        catch (FileNotFoundException ex)
        {
            logger.LogError(ex, "The classification file was not found.");
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "An unexpected error occurred while fetching classifications.");
            throw;
        }
    }

    /// <summary>
    /// Splits the classification properties into the property sets the API answers with, in the order
    /// of their first classification property.
    /// </summary>
    /// <remarks>
    /// Each classification property with a property set forms a set of its own, even when it shares
    /// that set with others; those without a set form a single group. Clients flatten the sets and
    /// regroup by name, so this shape is part of the API.
    /// </remarks>
    private static List<(PropertySetContent? PropertySet, List<ClassificationPropertyContent> Properties)> PropertySetGroups(
        IEnumerable<ClassificationPropertyContent> classificationProperties)
    {
        var groups = new List<(PropertySetContent? PropertySet, List<ClassificationPropertyContent> Properties)>();
        List<ClassificationPropertyContent>? withoutPropertySet = null;

        foreach (var classificationProperty in classificationProperties)
        {
            if (classificationProperty.PropertySet is { } propertySet)
            {
                groups.Add((propertySet, [classificationProperty]));
            }
            else if (withoutPropertySet is null)
            {
                withoutPropertySet = [classificationProperty];
                groups.Add((null, withoutPropertySet));
            }
            else
            {
                withoutPropertySet.Add(classificationProperty);
            }
        }

        return groups;
    }

    /// <summary>
    /// Maps a property set from the classification to a PropertySet.
    /// </summary>
    /// <param name="propertySet">The property set to be mapped, <c>null</c> for the properties without one.</param>
    /// <param name="classificationProperties">The classification properties associated with the property set.</param>
    /// <param name="accessRights">The access rights applicable to the properties.</param>
    /// <param name="guidelineClassificationId">The ID of the guideline classification for filtering access rights.</param>
    /// <param name="useCaseId">The ID of the use case for filtering access rights.</param>
    /// <param name="userGroups">The list of user groups for determining access rights.</param>
    /// <returns>The mapped PropertySet.</returns>
    private PropertySet MapPropertySet(PropertySetContent? propertySet, IEnumerable<ClassificationPropertyContent> classificationProperties, IEnumerable<AccessRight> accessRights, string guidelineClassificationId, Guid useCaseId, List<string> userGroups)
    {
        var properties = classificationProperties
            .Select(cp => MapProperty(cp, accessRights, guidelineClassificationId, useCaseId, userGroups))
            .ToList();

        // TODO: Improve workaround for properties withoutPropertySet
        if (propertySet == null)
        {
            return new PropertySet
            {
                Id = "NoPropertySet",
                Name = "NoPropertySet",
                Properties = properties,
                Right = GetSetRight(properties.Select(p => p.Right))
            };
        }

        return new PropertySet
        {
            Id = propertySet.Identifier ?? string.Empty,
            Name = propertySet.Name ?? string.Empty,
            Properties = properties,
            Right = GetSetRight(properties.Select(p => p.Right))
        };
    }

    /// <summary>
    /// Maps a property to a Property.
    /// </summary>
    /// <param name="classificationProperty">The classification property whose property is mapped.</param>
    /// <param name="accessRights">The access rights applicable to the property.</param>
    /// <param name="guidelineClassificationId">The ID of the guideline classification for filtering access rights.</param>
    /// <param name="useCaseId">The ID of the use case for filtering access rights.</param>
    /// <param name="userGroups">The list of user groups for determining the user group with most rights.</param>
    /// <returns>The mapped Property.</returns>
    private Property MapProperty(ClassificationPropertyContent classificationProperty, IEnumerable<AccessRight> accessRights, string guidelineClassificationId, Guid useCaseId, List<string> userGroups)
    {
        var property = classificationProperty.Property;

        var enumValues = classificationProperty.OfferedEnumItems()
            .Values()
            .Select(v => new PropertyEnumValue { Id = v.Key, Name = v.Value })
            .ToList();

        // Map accessRights to property access rights
        var propertyAccessRight = accessRights
            .Where(ar => ar.PropertyIdentifier == property?.Identifier
                && ar.ClassificationIdentifier == guidelineClassificationId
                && ar.UseCaseId == useCaseId
                && ar.UserGroupId.ToString() == accessRightHelper.GetUserGroupWithMostRights(guidelineClassificationId, property?.Identifier!, userGroups, accessRights, useCaseId))
            .SingleOrDefault();

        return new Property
        {
            Id = property?.Identifier ?? string.Empty,
            Name = property?.Name ?? string.Empty,
            Value = "",
            StorageType = property.ParsedStorageType(),
            Right = propertyAccessRight == null ? PropertyRight.None : propertyAccessRight.Right,
            PropertyType = property.ApiPropertyType(),
            EnumValues = enumValues,
        };
    }

    /// <summary>
    /// Determines the access right for a property set based on the rights of its properties.
    /// </summary>
    /// <param name="rights">The rights of the properties within the property set.</param>
    /// <returns>The determined PropertySetRight.</returns>
    private static PropertySetRight GetSetRight(IEnumerable<PropertyRight> rights)
    {
        bool hasWrite = rights.Any(r => r == PropertyRight.Write);
        bool hasRead = rights.Any(r => r == PropertyRight.Read);

        if (hasWrite && hasRead)
        {
            return PropertySetRight.Mixed;
        }

        if (hasWrite)
        {
            return PropertySetRight.Write;
        }

        if (hasRead && rights.All(r => r == PropertyRight.Read))
        {
            return PropertySetRight.Read;
        }

        return PropertySetRight.None;
    }

    /// <summary>
    /// Determines the access right for a classification based on the rights of its property sets.
    /// </summary>
    /// <param name="propertySetRights">The rights of the property sets within the classification.</param>
    /// <returns>The determined ClassificationRight.</returns>
    private static ClassificationRight GetClassificationRight(IEnumerable<PropertySetRight> propertySetRights)
    {
        if (propertySetRights.Any(psr => psr == PropertySetRight.Mixed))
        {
            return ClassificationRight.Mixed;
        }

        if (propertySetRights.All(psr => psr == PropertySetRight.Write))
        {
            return ClassificationRight.Write;
        }

        if (propertySetRights.Any(psr => psr == PropertySetRight.Read))
        {
            return ClassificationRight.Read;
        }

        return ClassificationRight.None;
    }

    /// <summary>
    /// Asynchronously retrieves user group identifiers using the provided authentication token.
    /// </summary>
    /// <param name="token">The authentication token of the user.</param>
    /// <param name="ct">Cancels the read.</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains a list of user group IDs.</returns>
    /// <exception cref="InvalidOperationException">Thrown when unable to retrieve user group information.</exception>
    private async Task<List<string>> GetUserGroupIdsAsync(string token, CancellationToken ct)
    {
        try
        {
            var groupIds = await userGroupProvider.GetUserGroupIdsAsync(token, ct);
            if (groupIds == null)
            {
                return new List<string>();
            }
            return groupIds;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Failed to fetch user group IDs for token");
            throw new InvalidOperationException("Unable to retrieve user group information", ex);
        }
    }

    /// <summary>
    /// The accessibility the rights of the user groups give on each classification in the use case.
    /// </summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="groupIds">The user groups of the caller.</param>
    /// <param name="ct">Cancels the read.</param>
    /// <exception cref="InvalidOperationException">Thrown when unable to retrieve access rights.</exception>
    private async Task<IReadOnlyDictionary<string, Accessibility>> GetAccessibilitiesAsync(Guid useCaseId, List<string> groupIds, CancellationToken ct)
    {
        try
        {
            return await accessRightsProvider.GetAccessibilitiesAsync(useCaseId, groupIds, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Failed to read the access rights from the access projection");
            throw new InvalidOperationException("Unable to retrieve access rights", ex);
        }
    }

    /// <summary>
    /// Filters the classification summaries down to those the user has write access to.
    /// </summary>
    private List<ClassificationList> FilterClassificationsByAccess(
        IReadOnlyList<ClassificationSummary> summaries,
        IReadOnlyDictionary<string, Accessibility> accessibilities)
    {
        try
        {
            // A Write right on any property of the classification makes it writable.
            return summaries
                .Where(s => accessibilities.GetValueOrDefault(s.Id) is Accessibility.FullControl or Accessibility.ReadWrite)
                .Select(s => new ClassificationList
                {
                    Id = s.Id,
                    Name = s.Name,
                    GuidelineName = s.GuidelineName
                })
                .ToList();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to filter classifications");
            return new List<ClassificationList>();
        }
    }
}
