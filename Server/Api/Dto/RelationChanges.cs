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

namespace Gaeco.Instance.Api.Dto;

/// <summary>Whether a requested relation change was sent to the event router.</summary>
public enum RelationOutcomeStatus
{
    /// <summary>Sent; the event router applies it or keeps the conflict.</summary>
    Sent,

    /// <summary>Left as it was; the reason says why.</summary>
    Skipped,
}

/// <summary>Why a relation change was skipped.</summary>
public enum RelationSkipReason
{
    /// <summary>The change was sent.</summary>
    None,

    /// <summary>The caller's rights on the two classifications do not allow the change.</summary>
    Forbidden,

    /// <summary>The use case does not hold one of the two active elements, or the relation to remove.</summary>
    NotFound,

    /// <summary>The relation would connect an element to itself.</summary>
    Invalid,
}

/// <summary>Whether a relation was to be created or removed.</summary>
public enum RelationChangeKind
{
    /// <summary>The relation was to be created.</summary>
    Create,

    /// <summary>The relation was to be removed.</summary>
    Remove,
}

/// <summary>The result for one requested relation change.</summary>
public class RelationOutcome
{
    /// <summary>Whether the relation was to be created or removed.</summary>
    public RelationChangeKind Change { get; set; }

    /// <summary>The subject of the relation.</summary>
    public string SubjectId { get; set; } = string.Empty;

    /// <summary>The ontology object property of the relation, as its full URI.</summary>
    public string PredicateUri { get; set; } = string.Empty;

    /// <summary>The object of the relation.</summary>
    public string ObjectId { get; set; } = string.Empty;

    /// <summary>Whether the change was sent.</summary>
    public RelationOutcomeStatus Status { get; set; }

    /// <summary>Why the change was skipped, <see cref="RelationSkipReason.None"/> when it was sent.</summary>
    public RelationSkipReason Reason { get; set; }

    /// <summary>The outcome of a change that was sent.</summary>
    public static RelationOutcome Sent(RelationChangeKind change, RelationCommand relation) =>
        Of(change, relation, RelationOutcomeStatus.Sent, RelationSkipReason.None);

    /// <summary>The outcome of a change that was left out.</summary>
    public static RelationOutcome Skipped(RelationChangeKind change, RelationCommand relation, RelationSkipReason reason) =>
        Of(change, relation, RelationOutcomeStatus.Skipped, reason);

    private static RelationOutcome Of(RelationChangeKind change, RelationCommand relation, RelationOutcomeStatus status, RelationSkipReason reason) => new()
    {
        Change = change,
        SubjectId = relation.SubjectId,
        PredicateUri = relation.PredicateUri,
        ObjectId = relation.ObjectId,
        Status = status,
        Reason = reason,
    };
}

/// <summary>
/// The answer to relation changes saved together: one outcome per requested relation and, when
/// any was sent, the batch the graph hub names once the event router handled it.
/// </summary>
public class RelationChangesResult : GraphWriteResponse
{
    /// <summary>One outcome per requested relation: removals first, then creations, each in request order.</summary>
    public List<RelationOutcome> Relations { get; set; } = [];
}
