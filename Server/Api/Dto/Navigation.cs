// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Domain.Models.Enums;
using Gaeco.Instance.Domain.Models.Navigation;

namespace Gaeco.Instance.Api.Dto;

/// <summary>
/// A relation followed from an element: the predicate and whether the element is its subject or object.
/// </summary>
public class BrowseRelation
{
    /// <summary>The ontology object property of the relation, as its full URI.</summary>
    public string PredicateUri { get; set; } = string.Empty;

    /// <summary>Whether the element is subject or object of the relation.</summary>
    public RelationDirection Direction { get; set; } = RelationDirection.Outgoing;
}

/// <summary>
/// A list request of the navigation view: the neighbours of an element along one or more relations,
/// or every element of some classifications.
/// </summary>
public class BrowseQuery
{
    /// <summary>The element whose neighbours are listed; <c>null</c> to list whole classifications.</summary>
    public string? InstanceId { get; set; }

    /// <summary>The relations followed from <see cref="InstanceId"/>; the neighbours along any of them are listed.</summary>
    public List<BrowseRelation> Relations { get; set; } = [];

    /// <summary>
    /// The classifications to list, or to narrow a list of neighbours down to. Empty: every
    /// classification the caller may read.
    /// </summary>
    public List<string> ClassificationIds { get; set; } = [];

    /// <summary>The elements the list is narrowed to, e.g. those of a filtered graph; <c>null</c> for no narrowing.</summary>
    public List<string>? InstanceIds { get; set; }

    /// <summary>Text the name or a readable value has to contain.</summary>
    public string? Search { get; set; }

    /// <summary>All of these have to hold; a filter on <c>name</c> applies to the name.</summary>
    public List<PropertyFilter> Filters { get; set; } = [];

    /// <summary>The sort keys, the first one first.</summary>
    public List<SortKey> Sort { get; set; } = [];

    /// <summary>How many elements are skipped.</summary>
    public int Skip { get; set; }

    /// <summary>How many elements are returned at most (up to 1000).</summary>
    public int Take { get; set; } = 100;

    /// <summary>The keys to count the values of: <c>classification</c> or property identifiers.</summary>
    public List<string> CountValuesOf { get; set; } = [];
}

/// <summary>One element of a list, with the values the caller may read.</summary>
public class BrowseItem
{
    /// <summary>The id of the element.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>The name of the element.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The classification of the element.</summary>
    public string ClassificationId { get; set; } = string.Empty;

    /// <summary>The version of the element; an edit sends the version it was based on.</summary>
    public long Version { get; set; }

    /// <summary>The recorded values the caller may read, by property identifier.</summary>
    public Dictionary<string, string> Properties { get; set; } = [];

    /// <summary>For neighbours: the requested relations that connect the element to the listed one.</summary>
    public List<BrowseRelation> Via { get; set; } = [];
}

/// <summary>One page of a list.</summary>
public class BrowseResult
{
    /// <summary>The elements of the page.</summary>
    public List<BrowseItem> Items { get; set; } = [];

    /// <summary>The number of elements matching search and filters.</summary>
    public int Total { get; set; }

    /// <summary>Per requested key, how often each value occurs.</summary>
    public Dictionary<string, List<ValueCount>> ValueCounts { get; set; } = [];
}

/// <summary>
/// The number of related elements per relation of an element, with the label of the relation.
/// </summary>
public class RelationCountResult
{
    /// <summary>The ontology object property of the relation, as its full URI.</summary>
    public string PredicateUri { get; set; } = string.Empty;

    /// <summary>Whether the element is subject or object of the relation.</summary>
    public RelationDirection Direction { get; set; }

    /// <summary>The classification of the elements at the other end.</summary>
    public string ClassificationId { get; set; } = string.Empty;

    /// <summary>The number of such elements the caller may read.</summary>
    public int Count { get; set; }

    /// <summary>The human-readable label of the relation, empty when the ontology has none.</summary>
    public string Label { get; set; } = string.Empty;
}

/// <summary>A classification the caller may read, with the number of its active elements: an entry of the start page.</summary>
public class ClassificationCount
{
    /// <summary>The classification.</summary>
    public string ClassificationId { get; set; } = string.Empty;

    /// <summary>The name of the classification; its identifier when the guideline does not know it.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The name of the guideline the classification belongs to, empty when unknown.</summary>
    public string GuidelineName { get; set; } = string.Empty;

    /// <summary>The number of active elements of the classification in the use case.</summary>
    public int Count { get; set; }
}

/// <summary>A property of a classification as the navigation view shows it: in columns, filters and editors.</summary>
public class SchemaProperty
{
    /// <summary>The identifier of the guideline property; values are keyed by it.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>The name of the property.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The property set the property belongs to, for grouping.</summary>
    public string PropertySetName { get; set; } = string.Empty;

    /// <summary>How values are stored, which decides editor and filter.</summary>
    public StorageType StorageType { get; set; } = StorageType.String;

    /// <summary>The kind of guideline property, e.g. <c>PropertyEnum</c> for a value list.</summary>
    public string PropertyType { get; set; } = string.Empty;

    /// <summary>The values of a value list.</summary>
    public List<MetadataPropertyEnumValue> EnumValues { get; set; } = [];

    /// <summary>The lower bound of a number.</summary>
    public string? Min { get; set; }

    /// <summary>The upper bound of a number.</summary>
    public string? Max { get; set; }

    /// <summary>Whether the guideline requires a value.</summary>
    public bool IsRequired { get; set; }

    /// <summary>Whether the caller may write the property.</summary>
    public bool IsWritable { get; set; }
}

/// <summary>The properties of a classification the caller may read, with what the caller may do.</summary>
public class ClassificationSchema
{
    /// <summary>The classification.</summary>
    public string ClassificationId { get; set; } = string.Empty;

    /// <summary>The name of the classification.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Whether the caller may create elements of the classification.</summary>
    public bool CanCreate { get; set; }

    /// <summary>Whether the caller may delete elements of the classification.</summary>
    public bool CanDelete { get; set; }

    /// <summary>The readable properties in guideline order.</summary>
    public List<SchemaProperty> Properties { get; set; } = [];
}
