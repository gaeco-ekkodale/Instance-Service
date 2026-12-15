// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Api.Services;
using System.Text.Json.Serialization;

namespace Gaeco.Instance.Api.Dto;

/// <summary>
/// The answer to an edit: create, update, delete, restore, or a relation added or removed.
/// </summary>
/// <remarks>
/// Sent with 202 once the edit is recorded; the event router handles it afterwards and echoes the
/// node state with the event ID as <c>CausedBy</c>, which reaches the client in <c>GraphChanged</c>
/// on the graph hub. Sent with 200 and no event IDs when the edit changed nothing.
/// </remarks>
public class GraphWriteResponse
{
    /// <summary>The instance the edit created, for a create.</summary>
    public string? Id { get; set; }

    /// <summary>
    /// What the graph hub names as the cause of the edit's changes (<c>CausedBy</c>): the event id of a
    /// single change, the batch id of an edit with several changes.
    /// </summary>
    public string? EventId { get; set; }

    /// <summary>The same as <see cref="EventId"/> as a list; empty when nothing changed.</summary>
    public List<string> EventIds { get; set; } = [];

    /// <summary>
    /// For a delete: by instance ID, the effective sources other than this service that set its
    /// values, e.g. <c>app-excel-importer/Rooms.xlsx</c>. Such a source likely still knows the instance,
    /// which then stays after the delete. Only instances with such sources are listed; left out when none.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, List<string>>? OtherSources { get; set; }

    /// <summary>Maps the result of an edit.</summary>
    public static GraphWriteResponse From(GraphWriteResult result) => new()
    {
        Id = result.Id,
        EventId = result.EventIds.FirstOrDefault(),
        EventIds = [.. result.EventIds],
        OtherSources = result.OtherSources.Count > 0
            ? result.OtherSources.ToDictionary(entry => entry.Key, entry => entry.Value.ToList(), StringComparer.Ordinal)
            : null,
    };
}
