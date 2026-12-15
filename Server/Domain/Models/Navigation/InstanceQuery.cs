// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.Instance.Domain.Models.Navigation;

/// <summary>
/// Direction of a relation seen from the element whose neighbours are listed.
/// </summary>
public enum RelationDirection
{
    /// <summary>The element is the subject: element -predicate-> neighbour.</summary>
    Outgoing,

    /// <summary>The element is the object: neighbour -predicate-> element.</summary>
    Incoming,
}

/// <summary>
/// Condition of a property filter. Values are stored as strings; numeric conditions compare only
/// values that are numbers, date conditions compare ISO 8601 strings.
/// </summary>
public enum FilterOperator
{
    /// <summary>The value is one of <see cref="PropertyFilter.Values"/> (a value list).</summary>
    In,

    /// <summary>The value is none of <see cref="PropertyFilter.Values"/>.</summary>
    NotIn,

    /// <summary>The value contains the first of <see cref="PropertyFilter.Values"/>, ignoring case.</summary>
    Contains,

    /// <summary>The numeric value is greater than or equal to the first value.</summary>
    AtLeast,

    /// <summary>The numeric value is less than or equal to the first value.</summary>
    AtMost,

    /// <summary>The date is on or after the first value.</summary>
    From,

    /// <summary>The date is on or before the first value.</summary>
    Until,

    /// <summary>A value is recorded.</summary>
    Recorded,

    /// <summary>No value is recorded.</summary>
    NotRecorded,
}

/// <summary>
/// A filter on one property of the listed elements.
/// </summary>
public class PropertyFilter
{
    /// <summary>The identifier of the guideline property the filter applies to, or <see cref="SortKey.Name"/> for the name.</summary>
    public string PropertyId { get; set; } = string.Empty;

    /// <summary>The condition.</summary>
    public FilterOperator Operator { get; set; }

    /// <summary>The values the condition compares with; unused for <see cref="FilterOperator.Recorded"/> and <see cref="FilterOperator.NotRecorded"/>.</summary>
    public List<string> Values { get; set; } = [];
}

/// <summary>
/// One key the list is sorted by.
/// </summary>
public class SortKey
{
    /// <summary>The name key: sorts by the element's name.</summary>
    public const string Name = "name";

    /// <summary>The type key: sorts by the element's classification.</summary>
    public const string Classification = "classification";

    /// <summary><see cref="Name"/>, <see cref="Classification"/> or the identifier of a property.</summary>
    public string Key { get; set; } = Name;

    /// <summary>Whether the order is descending.</summary>
    public bool Descending { get; set; }
}

/// <summary>A relation followed from an element: the predicate and whether the element is its subject or object.</summary>
/// <param name="PredicateUri">The ontology object property, as its full URI.</param>
/// <param name="Direction">Whether the element is subject or object of the relation.</param>
public sealed record FollowedRelation(string PredicateUri, RelationDirection Direction);

/// <summary>
/// Which elements of a use case a list shows and how: the neighbours of an element along some
/// relations, or every element of some classifications, searched, filtered, sorted and paged in
/// the database. Only active elements the use case holds are listed, and only the properties in
/// <see cref="ReadableProperties"/> are searched, filtered, sorted and counted, so a list never
/// reveals values the caller may not read.
/// </summary>
public class InstanceQuery
{
    /// <summary>The use case whose elements and relations are listed.</summary>
    public Guid UseCaseId { get; set; }

    /// <summary>The element whose neighbours are listed; <c>null</c> for every element of <see cref="ClassificationIds"/>.</summary>
    public string? NeighboursOf { get; set; }

    /// <summary>The relations followed from <see cref="NeighboursOf"/>; the neighbours along any of them are listed.</summary>
    public IReadOnlyList<FollowedRelation> Relations { get; set; } = [];

    /// <summary>The elements the list is narrowed to, e.g. those of a filtered graph; <c>null</c> for no narrowing.</summary>
    public IReadOnlyCollection<string>? InstanceIds { get; set; }

    /// <summary>The classifications the elements may have. Always set: those the caller may read.</summary>
    public IReadOnlyCollection<string> ClassificationIds { get; set; } = [];

    /// <summary>Per classification, the identifiers of the properties the caller may read.</summary>
    public IReadOnlyDictionary<string, IReadOnlyCollection<string>> ReadableProperties { get; set; } =
        new Dictionary<string, IReadOnlyCollection<string>>();

    /// <summary>Text the name or a readable value has to contain, ignoring case.</summary>
    public string? Search { get; set; }

    /// <summary>All of these have to hold.</summary>
    public List<PropertyFilter> Filters { get; set; } = [];

    /// <summary>The keys the list is sorted by, the first one first; by name when empty.</summary>
    public List<SortKey> Sort { get; set; } = [];

    /// <summary>How many elements of the sorted list are skipped.</summary>
    public int Skip { get; set; }

    /// <summary>How many elements are returned at most.</summary>
    public int Take { get; set; } = 100;

    /// <summary>
    /// Keys to count the values of (<see cref="SortKey.Classification"/> or a property identifier),
    /// for grouping and for the value lists of filters. The count of a key ignores the key's own
    /// filter, so the value list of a filter still shows the values it hides.
    /// </summary>
    public List<string> CountValuesOf { get; set; } = [];
}

/// <summary>
/// How often a value occurs in a list.
/// </summary>
public class ValueCount
{
    /// <summary>The value; <c>null</c> for elements without a recorded value.</summary>
    public string? Value { get; set; }

    /// <summary>The number of elements with this value.</summary>
    public int Count { get; set; }
}

/// <summary>
/// One page of a list, with the total and the requested value counts.
/// </summary>
public class InstancePage
{
    /// <summary>The elements of the page, in list order.</summary>
    public List<InstanceMetaData> Items { get; set; } = [];

    /// <summary>For a list of neighbours: per element of the page, the followed relations that connect it.</summary>
    public Dictionary<string, List<FollowedRelation>> Via { get; set; } = new(StringComparer.Ordinal);

    /// <summary>The number of elements matching search and filters.</summary>
    public int Total { get; set; }

    /// <summary>Per requested key, how often each value occurs among the matching elements.</summary>
    public Dictionary<string, List<ValueCount>> ValueCounts { get; set; } = [];
}

/// <summary>
/// The number of active elements an element is related to by one relation in a use case, per
/// classification of the other end.
/// </summary>
public class RelationCount
{
    /// <summary>The ontology object property of the relation, as its full URI.</summary>
    public string PredicateUri { get; set; } = string.Empty;

    /// <summary>Whether the element is subject or object of the relation.</summary>
    public RelationDirection Direction { get; set; }

    /// <summary>The classification of the elements at the other end.</summary>
    public string ClassificationId { get; set; } = string.Empty;

    /// <summary>The number of such elements.</summary>
    public int Count { get; set; }
}
