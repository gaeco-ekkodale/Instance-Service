// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using FastEndpoints;

namespace Gaeco.Instance.Api.Endpoints.Positions;

/// <summary>Requests addressing a board of a use case: <c>/{useCaseId}/Instances/graph/positions/{board}</c>.</summary>
public class BoardRequest : UseCaseRequest
{
    /// <summary>The board, such as <c>hierarchy</c>, bound from the route only.</summary>
    [RouteParam]
    public string Board { get; set; } = string.Empty;
}

/// <summary>What the routes and bodies of both endpoints may hold.</summary>
public static class PositionLimits
{
    /// <summary>The most places one save takes: every instance of a large IFC use case, with room.</summary>
    public const int MaxNodes = 250_000;

    /// <summary>The longest node ID taken.</summary>
    public const int MaxIdLength = 256;

    /// <summary>The longest sender taken.</summary>
    public const int MaxSenderLength = 64;

    /// <summary>A board is named like a grouping of the graph view: lower case, digits and dashes.</summary>
    public const string BoardPattern = "^[a-z][a-z0-9-]{0,39}$";
}
