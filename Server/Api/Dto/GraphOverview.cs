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

namespace Gaeco.Instance.Api.Dto;

/// <summary>
/// What a large graph is entered by: its classifications with their number of instances, and the
/// relations between them counted per predicate. Small enough to draw whatever the graph's size.
/// </summary>
public class GraphOverview
{
    /// <summary>How many instances the graph has.</summary>
    public int InstanceCount { get; set; }

    /// <summary>How many relations lead between its instances.</summary>
    public int RelationCount { get; set; }

    /// <summary>The classifications with instances, the largest first.</summary>
    public IEnumerable<GraphOverviewClass> Classes { get; set; } = [];

    /// <summary>The relations between the classifications, the most frequent first.</summary>
    public IEnumerable<GraphOverviewLink> Links { get; set; } = [];
}

/// <summary>A classification of a graph overview.</summary>
public class GraphOverviewClass
{
    /// <summary>The id of the classification.</summary>
    public string ClassificationId { get; set; } = string.Empty;

    /// <summary>The name of the classification.</summary>
    public string ClassificationName { get; set; } = string.Empty;

    /// <summary>The name of the guideline that defines the classification.</summary>
    public string GuidelineName { get; set; } = string.Empty;

    /// <summary>The accessibility the rights of the use case give on the classification.</summary>
    public Accessibility Accessibility { get; set; } = Accessibility.None;

    /// <summary>How many instances it has.</summary>
    public int InstanceCount { get; set; }
}

/// <summary>The relations of one predicate from the instances of one classification to those of another.</summary>
public class GraphOverviewLink
{
    /// <summary>The classification of the subjects.</summary>
    public string SubjectClassificationId { get; set; } = string.Empty;

    /// <summary>The URI of the predicate.</summary>
    public string PredicateUri { get; set; } = string.Empty;

    /// <summary>The label of the predicate from the ontologies, if there is one.</summary>
    public string? Label { get; set; }

    /// <summary>The classification of the objects.</summary>
    public string ObjectClassificationId { get; set; } = string.Empty;

    /// <summary>How many relations there are.</summary>
    public int Count { get; set; }
}
