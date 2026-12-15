// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Domain.Models.Navigation;

namespace Gaeco.Instance.Domain.Repositories;

/// <summary>
/// Reads what the navigation view shows of a use case: lists of elements and the relations of one
/// element, each answered by PostgreSQL from the metadata and the relations the use case holds.
/// Rights are not checked here; the caller passes what may be read.
/// </summary>
public interface INavigationRepository
{
    /// <summary>
    /// One page of a list of elements, searched, filtered, sorted and paged in the database, with
    /// the total and the requested value counts.
    /// </summary>
    /// <param name="query">What to list; see <see cref="InstanceQuery"/>.</param>
    /// <param name="ct">Cancels the queries.</param>
    /// <exception cref="ArgumentException">A filter value is not a number where a number is compared.</exception>
    Task<InstancePage> QueryAsync(InstanceQuery query, CancellationToken ct = default);

    /// <summary>
    /// How many active elements an element is related to in a use case, per relation, direction
    /// and classification of the other end.
    /// </summary>
    /// <param name="useCaseId">The use case whose relations count.</param>
    /// <param name="instanceId">The element.</param>
    /// <param name="ct">Cancels the query.</param>
    Task<IReadOnlyList<RelationCount>> CountRelationsAsync(Guid useCaseId, string instanceId, CancellationToken ct = default);
}
