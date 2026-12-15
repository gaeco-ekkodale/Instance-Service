// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.Instance.Domain.Models.Messaging;

/// <summary>
/// The graph changes of one request made through the REST API, waiting to be published to the
/// service's inbox: one event is a single change, several are one change batch.
/// </summary>
/// <remarks>
/// Written in the transaction of the request, so a change is either recorded and published later or
/// not made at all. The row is deleted once the broker has its Kafka transaction.
/// </remarks>
public class OutboxMessage
{
    /// <summary>Ascending; the rows are published in this order.</summary>
    public long Id { get; set; }

    /// <summary>
    /// The <c>BatchId</c> of a change batch, which the router names as the cause of its states; null
    /// for a single change. A new one after a failed attempt.
    /// </summary>
    public Guid? BatchId { get; set; }

    /// <summary>The events, in their order.</summary>
    public List<OutboxEvent> Events { get; set; } = [];

    /// <summary>When the request recorded them; their <c>ce_time</c>.</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>One inbox event of an <see cref="OutboxMessage"/>.</summary>
public class OutboxEvent
{
    /// <summary>The <c>ce_type</c>, e.g. <c>NodeUpserted</c>.</summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>The <c>ce_id</c>, which the router names as the cause of a single change's state.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>The body as JSON, without <c>BatchId</c>.</summary>
    public string Body { get; set; } = string.Empty;
}
