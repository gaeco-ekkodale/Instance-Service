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
/// How far the service is behind one stream of events it consumes, as sent over the progress hub.
/// </summary>
/// <param name="Source">
/// The stream: <c>guidelines</c>, <c>ontologies</c>, <c>accessRights</c>, <c>useCases</c> and
/// <c>graphChanges</c> (the state topics) consumed, <c>graphOutbox</c> (the graph changes made through
/// the REST API) published.
/// </param>
/// <param name="Pending">Events not applied (or not published) yet; 0 when caught up.</param>
/// <param name="Applied">
/// For guidelines, ontologies, access rights and use cases the read position saved with the data
/// (for access rights the sum over its two topics): not a count, but it changes whenever something
/// was applied. For the graph outbox the rows published since it was last empty, the size of the last
/// round once it is empty again. 0 for graph changes.
/// </param>
/// <param name="SubjectId">
/// Graph changes name the use case not caught up while it is the only one; <c>null</c> otherwise.
/// </param>
/// <param name="Retrying">True while publishing the graph outbox fails and is retried; false for the streams read.</param>
/// <param name="Rereading">
/// True while a stream is read again from the start of its topic because the topic no longer fits
/// what the service applied (recreated, truncated, or no read position yet), also while an empty topic
/// is kept from replacing what the service holds.
/// </param>
/// <param name="BatchOpen">Always false: every stream rebuilds in place, so what it reads is visible at once.</param>
/// <param name="BatchEvents">Always 0, see <paramref name="BatchOpen"/>.</param>
public sealed record ConsumptionProgressDTO(
    string Source, long Pending, long Applied, string? SubjectId, bool Retrying, bool Rereading = false,
    bool BatchOpen = false, long BatchEvents = 0);
