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
/// How far the state topic reader has read one partition of a topic.
/// </summary>
/// <remarks>
/// Kept in this service's own database rather than only on the broker, so the read position can
/// never outlive the data it produced, with the id of the topic it belongs to: a position of a topic
/// that was recreated since does not fit the topic any more. The reader still commits to Kafka as
/// well, but only so lag stays visible in the tooling; the position it resumes from is always this one.
/// </remarks>
public class ConsumerCheckpoint
{
    /// <summary>The topic that was read.</summary>
    public string Topic { get; set; } = string.Empty;

    /// <summary>The partition that was read.</summary>
    public int Partition { get; set; }

    /// <summary>The offset of the next message to read, i.e. one past the last one handled.</summary>
    public long NextOffset { get; set; }

    /// <summary>The Kafka id of the topic the position belongs to; null for a broker without topic ids.</summary>
    public string? TopicId { get; set; }

    /// <summary>The generation of the read: what it delivers is marked with it. A rebuild takes a higher one.</summary>
    public long Generation { get; set; }

    /// <summary>
    /// True while the topic is read again from its start; at its end, what keeps an older generation
    /// is let go. A restart resumes the rebuild at <see cref="NextOffset"/>.
    /// </summary>
    public bool Rebuilding { get; set; }

    /// <summary>The consumer group that last wrote the position; for information only.</summary>
    public string ConsumerGroup { get; set; } = string.Empty;

    /// <summary>When the position last moved.</summary>
    public DateTimeOffset UpdatedAt { get; set; }
}
