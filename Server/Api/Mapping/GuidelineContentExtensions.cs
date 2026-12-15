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
using Gaeco.Instance.Domain.Models.Enums;

namespace Gaeco.Instance.Api.Mapping;

/// <summary>
/// Reads guideline content the way the API presents a property to clients.
/// </summary>
/// <remarks>
/// The property type names (<c>PropertySimple</c>, <c>PropertyEnum</c>, ...) are part of the API:
/// clients pick their input widget by them.
/// </remarks>
public static class GuidelineContentExtensions
{
    /// <summary>The API property type of a simple property, and of any kind it does not know.</summary>
    public const string PropertySimple = "PropertySimple";

    /// <summary>The API property type of an enum property.</summary>
    public const string PropertyEnum = "PropertyEnum";

    /// <summary>The API property type of a tree property.</summary>
    public const string PropertyTree = "PropertyTree";

    /// <summary>The API property type of a super-enum property.</summary>
    public const string PropertySuperEnum = "PropertySuperEnum";

    private static readonly IReadOnlyDictionary<string, string> NoValues = new Dictionary<string, string>();

    /// <summary>The API property type of <paramref name="property"/>; <see cref="PropertySimple"/> without one.</summary>
    public static string ApiPropertyType(this PropertyContent? property) => property?.Kind switch
    {
        PropertyKinds.Enum => PropertyEnum,
        PropertyKinds.Tree => PropertyTree,
        PropertyKinds.SuperEnum => PropertySuperEnum,
        // Unknown kinds are offered as a plain value.
        _ => PropertySimple
    };

    /// <summary>
    /// The storage type of <paramref name="property"/>; <see cref="StorageType.String"/> when missing or
    /// unknown, so a value can always be entered as text.
    /// </summary>
    public static StorageType ParsedStorageType(this PropertyContent? property) =>
        Enum.TryParse<StorageType>(property?.StorageType, out var storageType) ? storageType : StorageType.String;

    /// <summary>
    /// The bounds that apply to a classification property: those of a simple assignment, else those of
    /// a simple property, else none.
    /// </summary>
    /// <remarks>
    /// A simple assignment wins as a whole, even where it leaves a bound open: the classification
    /// restates the range, it does not narrow the property's one bound by bound.
    /// </remarks>
    public static (string? Min, string? Max) Bounds(this ClassificationPropertyContent classificationProperty)
    {
        if (classificationProperty.Assignment is { Kind: AssignmentKinds.Simple } assignment)
            return (assignment.Min, assignment.Max);

        if (classificationProperty.Property is { Kind: PropertyKinds.Simple } property)
            return (property.Min, property.Max);

        return (null, null);
    }

    /// <summary>The enum items of an enum property, none for any other kind.</summary>
    public static IReadOnlyList<EnumItemContent> EnumItems(this PropertyContent? property) =>
        property is { Kind: PropertyKinds.Enum, Enums: { } enums } ? enums : [];

    /// <summary>
    /// The enum items a classification property offers: only the preselected one when its enum
    /// assignment preselects an item the property has, otherwise all of them.
    /// </summary>
    public static IEnumerable<EnumItemContent> OfferedEnumItems(this ClassificationPropertyContent classificationProperty)
    {
        var items = classificationProperty.Property.EnumItems();

        if (classificationProperty.Assignment is { Kind: AssignmentKinds.Enum, SelectedEnumId: { } selectedId }
            && items.FirstOrDefault(item => item.Id == selectedId) is { } selected)
        {
            return [selected];
        }

        return items;
    }

    /// <summary>The values of <paramref name="items"/> as key/value pairs, in guideline order.</summary>
    public static IEnumerable<KeyValuePair<string, string>> Values(this IEnumerable<EnumItemContent> items) =>
        items.SelectMany(item => item.Values ?? NoValues);
}
