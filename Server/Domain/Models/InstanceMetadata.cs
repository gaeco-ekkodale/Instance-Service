// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.Instance.Domain.Models;

/// <summary>
/// Represents the metadata of an instance.
/// </summary>
public class InstanceMetaData
{
    /// <summary>
    /// Gets or sets the ID of the instance: the platform-wide GUID the node is known by everywhere,
    /// assigned by whichever producer first had reason to name this thing. It is what the graph
    /// vertex is keyed by, and what every event about the node carries.
    /// </summary>
    /// <remarks>
    /// Taken from the message, not minted here. There is no second identifier space: what the
    /// instance is called in a source system stays in that producer's own mapping table.
    /// </remarks>
    public string Id { get; set; } = Guid.NewGuid().ToString();

    /// <summary>
    /// Gets or sets the name of the instance.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the classification ID of the instance.
    /// </summary>
    public string ClassificationId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the property values of the instance: those of its current version that the
    /// state topic of any use case holding it delivered. What a use case shows of them is reduced
    /// by its access rights.
    /// </summary>
    public Dictionary<string, string> Properties { get; set; } = new Dictionary<string, string>();

    /// <summary>
    /// The effective source of each value in <see cref="Properties"/> as the event router names it,
    /// keyed the same: the module that set it, with its sub-source (<c>app-excel-importer/Rooms.xlsx</c>).
    /// A value without an entry came without one.
    /// </summary>
    public Dictionary<string, string> Sources { get; set; } = new Dictionary<string, string>();

    /// <summary>
    /// The version of the node in the event router: one more with every change it applied. An edit
    /// sends the version it was based on.
    /// </summary>
    public long Version { get; set; }

    /// <summary>One of <see cref="InstanceStatus"/>.</summary>
    public string Status { get; set; } = InstanceStatus.Active;

    /// <summary>The source that archived the instance, while it is archived.</summary>
    public string? ArchivedBy { get; set; }

    /// <summary>When it was archived, while it is archived.</summary>
    public DateTimeOffset? ArchivedAt { get; set; }

    /// <summary><c>Withdrawn</c> or <c>Manual</c>, as the event router names it, while it is archived.</summary>
    public string? ArchiveCause { get; set; }

    /// <summary>Whether the instance is archived and therefore left out of the graph, the tables and the search.</summary>
    public bool IsArchived => Status == InstanceStatus.Archived;
}

/// <summary>The values of <see cref="InstanceMetaData.Status"/>.</summary>
public static class InstanceStatus
{
    /// <summary>In use.</summary>
    public const string Active = "active";

    /// <summary>Archived: kept with its values, but not shown.</summary>
    public const string Archived = "archived";
}
