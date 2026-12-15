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
/// Where the flushes of staged graph writes spent their time, summed over the flushes of one
/// repository instance, for the timing log of a batch.
/// </summary>
public sealed class FlushTimings
{
    /// <summary>How many flushes ran.</summary>
    public int Flushes { get; set; }

    /// <summary>Writing and deleting the metadata rows in PostgreSQL.</summary>
    public TimeSpan Postgres { get; set; }

    /// <summary>Deleting edges and vertices in ArcadeDB.</summary>
    public TimeSpan Deletions { get; set; }

    /// <summary>Upserting vertices in ArcadeDB.</summary>
    public TimeSpan Vertices { get; set; }

    /// <summary>Upserting edges in ArcadeDB.</summary>
    public TimeSpan Edges { get; set; }

    /// <summary>Of the ArcadeDB times, looking up the record IDs of the vertices.</summary>
    public TimeSpan Lookups { get; set; }

    /// <summary>Of the ArcadeDB times, reading the edges that exist already.</summary>
    public TimeSpan EdgeReads { get; set; }

    /// <summary>How many vertices were upserted.</summary>
    public int VertexCount { get; set; }

    /// <summary>How many edges were upserted.</summary>
    public int EdgeCount { get; set; }

    /// <summary>How many vertices and edges were deleted, or asked to be.</summary>
    public int DeleteCount { get; set; }
}
