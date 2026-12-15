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
/// An instance with the instances it is directly related to, and the relations between it and them.
/// </summary>
/// <param name="Center">The instance.</param>
/// <param name="Neighbours">Its neighbours, at most as many as were asked for.</param>
/// <param name="Relations">The relations between the instance and the neighbours returned.</param>
/// <param name="NeighbourCount">How many neighbours it has in all, including those left out.</param>
public sealed record Neighbourhood(
    Instance Center,
    IReadOnlyList<Instance> Neighbours,
    IReadOnlyList<InstanceRelation> Relations,
    int NeighbourCount);
