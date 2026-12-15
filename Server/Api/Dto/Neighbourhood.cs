// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.Instance.Api.Dto;

/// <summary>
/// An instance with its direct neighbours and the relations between it and them.
/// </summary>
public class Neighbourhood
{
    /// <summary>The instance first, then its neighbours, at most as many as were asked for.</summary>
    public IEnumerable<Instance> Instances { get; set; } = [];

    /// <summary>The relations between the instance and the neighbours returned.</summary>
    public IEnumerable<InstanceRelation> Relations { get; set; } = [];

    /// <summary>How many neighbours the instance has, including those left out.</summary>
    public int NeighbourCount { get; set; }
}
