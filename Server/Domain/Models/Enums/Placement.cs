// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.Instance.Domain.Models.Enums;

/// <summary>How nodes came to their places on a board.</summary>
public enum Placement
{
    /// <summary>Moved by a person, or a move undone or redone: replaces the places, set by hand.</summary>
    Move,

    /// <summary>Placed by the layout because they had no place yet: only nodes without one take it.</summary>
    Place,

    /// <summary>Everything laid out anew: replaces the places, none of them set by hand any more.</summary>
    Arrange
}
