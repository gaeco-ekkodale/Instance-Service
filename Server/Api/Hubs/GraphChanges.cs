// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.Instance.Api.Hubs;

/// <summary>
/// The nodes of a use case that changed, by ID only. The second argument of
/// <see cref="GraphHub.GraphChangedEvent"/>; <c>null</c> there when the nodes are not known or more
/// than <see cref="GraphHub.MaxAnnouncedIds"/> changed, and the whole graph is to be read again.
/// </summary>
/// <param name="Upserted">Nodes written, or whose relations changed. Read them again with their relations.</param>
/// <param name="Deleted">Nodes deleted. Their relations are gone with them.</param>
public sealed record GraphChanges(IReadOnlyList<string> Upserted, IReadOnlyList<string> Deleted);
