// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Api.Dto;

namespace Gaeco.Instance.Api.Hubs;

/// <summary>
/// Nodes of a board were placed. The second argument of <see cref="GraphHub.PositionsChangedEvent"/>.
/// </summary>
/// <param name="Board">The board.</param>
/// <param name="Sequence">The sequence of the write. A client holding the one before applies the places; one holding an older one reads what changed since.</param>
/// <param name="Placement">How they were placed, the name of a <see cref="Domain.Models.Enums.Placement"/>.</param>
/// <param name="Sender">What the saving client sent along, so that it can tell its own save.</param>
/// <param name="Nodes">The places, or <c>null</c> when more than <see cref="GraphHub.MaxAnnouncedIds"/> were set and are to be read.</param>
public sealed record PositionsChanged(string Board, long Sequence, string Placement, string? Sender, NodePositions? Nodes);
