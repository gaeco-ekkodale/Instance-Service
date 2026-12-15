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

namespace Gaeco.Instance.Domain.Repositories;

/// <summary>A node and its place on a board.</summary>
/// <param name="NodeId">The node.</param>
/// <param name="X">The place in graph units.</param>
/// <param name="Y">The place in graph units.</param>
/// <param name="ByHand">Whether a person put it there.</param>
public sealed record PlacedNode(string NodeId, float X, float Y, bool ByHand = false);

/// <summary>Places of a board.</summary>
/// <param name="Sequence">The sequence of the board when it was read; 0 for a board never written.</param>
/// <param name="Nodes">The places read.</param>
public sealed record BoardPlaces(long Sequence, IReadOnlyList<PlacedNode> Nodes);

/// <summary>What a write took over.</summary>
/// <param name="Sequence">The sequence it was given.</param>
/// <param name="Nodes">The places it set, with the flag they were stored with.</param>
public sealed record WrittenPlaces(long Sequence, IReadOnlyList<PlacedNode> Nodes);

/// <summary>
/// The places of the nodes on the boards of a use case. The last write of a node wins; every write
/// that changed something gets the next sequence number of its board, so that a reader can ask for
/// what changed since the number it saw last.
/// </summary>
public interface INodePositionStore
{
    /// <summary>The places of a board set after <paramref name="since"/>; all of them for 0.</summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="board">The board.</param>
    /// <param name="since">The sequence the reader holds.</param>
    /// <param name="ct">A cancellation token.</param>
    Task<BoardPlaces> Read(Guid useCaseId, string board, long since, CancellationToken ct = default);

    /// <summary>Writes places as one batch, see <see cref="Placement"/>.</summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="board">The board.</param>
    /// <param name="nodes">The places; for a node given twice the last one counts. The flag is taken from <paramref name="placement"/>.</param>
    /// <param name="placement">How they were placed.</param>
    /// <param name="updatedBy">Who placed them.</param>
    /// <param name="ct">A cancellation token.</param>
    /// <returns>What was written, or <c>null</c> when nothing was and the sequence stayed.</returns>
    Task<WrittenPlaces?> Write(
        Guid useCaseId, string board, IReadOnlyCollection<PlacedNode> nodes, Placement placement, string updatedBy, CancellationToken ct = default);

    /// <summary>Forgets every board of a use case.</summary>
    Task DeleteUseCase(Guid useCaseId, CancellationToken ct = default);
}
