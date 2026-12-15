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
/// Instances with every relation that touches them, each relation once. The instances carry no
/// <see cref="Instance.Relations"/>.
/// </summary>
/// <param name="Instances">The instances.</param>
/// <param name="Relations">The relations they are subject or object of, also those to or from other instances.</param>
public sealed record GraphPart(IReadOnlyList<Instance> Instances, IReadOnlyList<InstanceRelation> Relations)
{
    /// <summary>No instances and no relations.</summary>
    public static GraphPart Empty { get; } = new([], []);
}
