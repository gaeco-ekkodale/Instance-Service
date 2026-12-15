// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Domain.Repositories;

namespace Gaeco.Instance.Api.Dto;

/// <summary>
/// Places of nodes on a board, as columns: the nth node is at (X[n], Y[n]). Tens of thousands of
/// nodes are a fraction of the size this way that they would be as one object each.
/// </summary>
public class NodePositions
{
    /// <summary>The nodes.</summary>
    public List<string> Ids { get; set; } = [];

    /// <summary>Where each lies across, in graph units.</summary>
    public List<float> X { get; set; } = [];

    /// <summary>Where each lies down, in graph units.</summary>
    public List<float> Y { get; set; } = [];

    /// <summary>Indexes into <see cref="Ids"/> of the nodes a person put where they are.</summary>
    public List<int> ByHand { get; set; } = [];

    /// <summary>The places as columns.</summary>
    public static T From<T>(IReadOnlyList<PlacedNode> nodes) where T : NodePositions, new()
    {
        var positions = new T
        {
            Ids = new List<string>(nodes.Count),
            X = new List<float>(nodes.Count),
            Y = new List<float>(nodes.Count)
        };
        for (var at = 0; at < nodes.Count; at++)
        {
            var node = nodes[at];
            positions.Ids.Add(node.NodeId);
            positions.X.Add(node.X);
            positions.Y.Add(node.Y);
            if (node.ByHand)
                positions.ByHand.Add(at);
        }
        return positions;
    }
}

/// <summary>The places of a board, or those set since a sequence.</summary>
public class BoardPositions : NodePositions
{
    /// <summary>The sequence of the board when it was read; ask for what changed since this one next.</summary>
    public long Sequence { get; set; }

    /// <summary>Whether the caller may place nodes on the board.</summary>
    public bool CanWrite { get; set; }
}

/// <summary>What a save took over.</summary>
public class SavedPositions
{
    /// <summary>The sequence of the write, or <c>null</c> when nothing changed.</summary>
    public long? Sequence { get; set; }

    /// <summary>How many places were set.</summary>
    public int Written { get; set; }
}
