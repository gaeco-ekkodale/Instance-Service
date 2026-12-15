// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.Instance.Domain.Models.Graph;

/// <summary>
/// Where a node lies on a board of a use case, as the graph view draws it. Layout data of this
/// module, shared by everyone looking at the board, and never part of a graph event.
/// </summary>
public class NodePosition
{
    /// <summary>The use case.</summary>
    public Guid UseCaseId { get; set; }

    /// <summary>The board, see <see cref="PositionBoard"/>.</summary>
    public string Board { get; set; } = string.Empty;

    /// <summary>The node.</summary>
    public string NodeId { get; set; } = string.Empty;

    /// <summary>The place in graph units.</summary>
    public float X { get; set; }

    /// <summary>The place in graph units.</summary>
    public float Y { get; set; }

    /// <summary>Whether a person put it there, rather than the layout.</summary>
    public bool ByHand { get; set; }

    /// <summary>The <see cref="PositionBoard.Sequence"/> of the write that set it last.</summary>
    public long Sequence { get; set; }

    /// <summary>When it was set last.</summary>
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>Who set it last: the subject of the token.</summary>
    public string UpdatedBy { get; set; } = string.Empty;
}

/// <summary>
/// A board of a use case: one arrangement of its nodes, for now one per grouping of the graph view.
/// </summary>
public class PositionBoard
{
    /// <summary>The use case.</summary>
    public Guid UseCaseId { get; set; }

    /// <summary>The name of the board, such as <c>hierarchy</c>.</summary>
    public string Board { get; set; } = string.Empty;

    /// <summary>Counts the writes to the board; every write that changed a position takes the next one.</summary>
    public long Sequence { get; set; }
}
