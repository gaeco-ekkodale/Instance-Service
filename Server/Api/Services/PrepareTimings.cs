// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.Instance.Api.Services;

/// <summary>
/// Where the last <see cref="IGraphEventApplier.Prepare"/> spent its time, for the timing log of a batch.
/// </summary>
public sealed class PrepareTimings
{
    /// <summary>Reading the metadata of the nodes the messages name.</summary>
    public TimeSpan Metadata { get; set; }

    /// <summary>Reading the use cases holding the nodes.</summary>
    public TimeSpan Memberships { get; set; }

    /// <summary>Reading the use cases holding the relations.</summary>
    public TimeSpan RelationMemberships { get; set; }

    /// <summary>Reading the relations parked at the nodes, and the other ends of those a new node draws.</summary>
    public TimeSpan Parks { get; set; }
}
