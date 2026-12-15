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
/// A relation one of whose ends has not arrived yet.
/// </summary>
/// <remarks>
/// A relation is keyed by its subject, so if the producer sent the subject node at all, it has been
/// processed by the time the edge is. The object gets no such guarantee: it can come from another
/// partition, another producer, or simply later. Rather than reject the edge - which would make a
/// correct import fail on message order - it is parked here and drawn as soon as the missing node
/// appears.
/// <para/>
/// Every node upsert therefore looks for parked edges that touch it. That is an indexed lookup on a
/// table that is empty in the ordinary case.
/// </remarks>
public class PendingRelation
{
    /// <summary>Surrogate key. The relation identity is the triple below.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>The node the relation starts at.</summary>
    public string SubjectId { get; set; } = string.Empty;

    /// <summary>The ontology object property expressing the relation.</summary>
    public string PropertyUri { get; set; } = string.Empty;

    /// <summary>The node the relation points at.</summary>
    public string ObjectId { get; set; } = string.Empty;

    /// <summary>
    /// The use case the relation was claimed under. Kept so the state event published when the
    /// relation finally resolves goes to the same topic it would have gone to straight away.
    /// </summary>
    public Guid UseCaseId { get; set; }

    /// <summary>
    /// When it was parked. An edge whose other end never arrives would otherwise sit here forever;
    /// what the cutoff should be is still open.
    /// </summary>
    public DateTimeOffset ReceivedAt { get; set; } = DateTimeOffset.UtcNow;
}
