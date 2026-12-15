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

namespace Gaeco.Instance.Api.Dto.Request;

/// <summary>Places of nodes saved together: one move, or everything laid out anew.</summary>
public class SavePositions
{
    /// <summary>How they came to their places.</summary>
    public Placement Placement { get; set; }

    /// <summary>The nodes.</summary>
    public List<string> Ids { get; set; } = [];

    /// <summary>Where each lies across, in graph units.</summary>
    public List<float> X { get; set; } = [];

    /// <summary>Where each lies down, in graph units.</summary>
    public List<float> Y { get; set; } = [];

    /// <summary>Chosen by the client, handed back with the announcement so that it can tell its own saves.</summary>
    public string? Sender { get; set; }
}
