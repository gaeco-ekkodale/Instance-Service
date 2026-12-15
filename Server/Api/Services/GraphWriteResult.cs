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
/// What an edit recorded: the id the graph hub names as the cause of its changes once the event
/// router handled them.
/// </summary>
/// <param name="EventIds">
/// The event id of a single change, or the batch id of several changes; empty when nothing changed.
/// </param>
/// <param name="Id">The node the edit created, for a create.</param>
public sealed record GraphWriteResult(IReadOnlyList<string> EventIds, string? Id = null)
{
    /// <summary>An edit that changed nothing and was therefore not recorded.</summary>
    public static GraphWriteResult Unchanged { get; } = new([]);

    /// <summary>
    /// For a delete: by instance, the effective sources other than this service that set its values,
    /// e.g. an import. Such a source likely still knows the instance, which then stays. Only instances
    /// with such sources are listed.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> OtherSources { get; init; } =
        new Dictionary<string, IReadOnlyList<string>>();
}
