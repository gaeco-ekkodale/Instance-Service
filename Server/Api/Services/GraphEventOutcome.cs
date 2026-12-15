// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Graph.Contracts;

namespace Gaeco.Instance.Api.Services;

/// <summary>
/// One message of a state topic, read: what it is about, the use case and the body.
/// </summary>
/// <param name="Key">The parsed key: <c>node/{id}</c>, <c>rel/{s}/{p}/{o}</c> or <c>batch/{batchId}</c>.</param>
/// <param name="UseCase">The use case, from the topic name.</param>
/// <param name="State">
/// The body read by its event type: <see cref="NodeState"/>, <see cref="RelationState"/> or
/// <see cref="BatchApplied"/>; <c>null</c> for a tombstone.
/// </param>
/// <param name="Time">The <c>ce_time</c> header, if any.</param>
/// <param name="Generation">The generation of the use case's read; what the message lets the use case hold is marked with it.</param>
/// <param name="Rebuilding">True while the topic is read again from its start: what is unchanged is not announced.</param>
public sealed record GraphStateMessage(
    GraphKey Key, Guid UseCase, StateEvent? State, DateTimeOffset? Time = null, long Generation = 0, bool Rebuilding = false);

/// <summary>
/// What became of a message of a state topic.
/// </summary>
public enum GraphEventStatus
{
    /// <summary>The graph changed.</summary>
    Applied,

    /// <summary>
    /// Understood but not yet shown - a relation one of whose ends is missing or archived. Parked,
    /// and drawn once both ends are active.
    /// </summary>
    Deferred,

    /// <summary>Nothing to do, e.g. a state older than the one stored.</summary>
    Skipped,

    /// <summary>Not applicable at all; logged and passed over rather than retried.</summary>
    Rejected,
}

/// <summary>
/// The result of applying one message.
/// </summary>
/// <param name="Status">What happened.</param>
/// <param name="Reason">Why, when it was deferred, skipped or rejected. For the log.</param>
public sealed record GraphEventOutcome(GraphEventStatus Status, string? Reason = null)
{
    /// <summary>The message changed the graph.</summary>
    public static GraphEventOutcome Applied() => new(GraphEventStatus.Applied);

    /// <summary>The relation was parked until both its ends are active.</summary>
    public static GraphEventOutcome Deferred(string reason) => new(GraphEventStatus.Deferred, reason);

    /// <summary>The message changes nothing.</summary>
    public static GraphEventOutcome Skipped(string reason) => new(GraphEventStatus.Skipped, reason);

    /// <summary>The message cannot be applied, now or later.</summary>
    public static GraphEventOutcome Rejected(string reason) => new(GraphEventStatus.Rejected, reason);
}
