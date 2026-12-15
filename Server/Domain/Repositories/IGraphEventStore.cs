// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Domain.Models.Graph;

namespace Gaeco.Instance.Domain.Repositories;

/// <summary>
/// The bookkeeping that applying graph events needs beside the graph itself: the relations waiting
/// for a node.
/// </summary>
/// <remarks>
/// Separate from <see cref="IInstanceRepository"/> because none of it is part of the graph: a parked
/// relation disappears the moment it resolves.
/// </remarks>
public interface IGraphEventStore
{
    /// <summary>
    /// Whether any relation is parked at all. When none is, a batch can skip looking for relations
    /// waiting for its nodes.
    /// </summary>
    Task<bool> AnyParked(CancellationToken cancellationToken = default);

    /// <summary>
    /// The parked relations that touch any of <paramref name="nodeIds"/> at either end, read in a few
    /// queries: the candidates to draw now that they exist. Either end can be the missing one: a
    /// producer that sends an edge before the node it starts at is unusual but not wrong.
    /// </summary>
    Task<IReadOnlyList<PendingRelation>> WaitingFor(IReadOnlyCollection<string> nodeIds, CancellationToken cancellationToken = default);

    /// <summary>
    /// Parks relations one of whose ends does not exist yet; one parked already, by subject, predicate
    /// and object, is left as it is.
    /// </summary>
    Task Park(IReadOnlyCollection<PendingRelation> relations, CancellationToken cancellationToken = default);

    /// <summary>
    /// Forgets every parked relation that touches any of <paramref name="nodeIds"/> at either end.
    /// Used when the nodes are deleted: an edge waiting for a node that has just been removed will
    /// never be drawn.
    /// </summary>
    Task ReleaseTouching(IEnumerable<string> nodeIds, CancellationToken cancellationToken = default);

    /// <summary>
    /// Forgets parked relations by subject, predicate and object, whether or not they were ever drawn.
    /// Used when the relations are deleted before an end arrived.
    /// </summary>
    Task Release(
        IReadOnlyCollection<(string SubjectId, string PropertyUri, string ObjectId)> relations,
        CancellationToken cancellationToken = default);
}
