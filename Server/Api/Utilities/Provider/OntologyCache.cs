// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Ontology.Projection;

namespace Gaeco.Instance.Api.Utilities.Provider;

/// <summary>
/// Keeps the class hierarchy and the predicate labels of the ontology projection in memory until
/// the projection changes. Singleton.
/// </summary>
/// <remarks>
/// Every read compares <see cref="IOntologyCatalog.GetVersionAsync"/> (one small query) with the
/// version the snapshot was loaded at and reloads on a difference. The version is read before the
/// content, so a snapshot is never older than its version, and concurrent reloads need no lock:
/// a snapshot stored by a slower reload is replaced on the next read.
/// </remarks>
public sealed class OntologyCache
{
    private volatile OntologySnapshot? _snapshot;

    /// <summary>The snapshot of the current projection version, loaded through <paramref name="catalog"/> if needed.</summary>
    /// <param name="catalog">The catalog of the calling scope.</param>
    /// <param name="ct">A cancellation token.</param>
    public async Task<OntologySnapshot> GetAsync(IOntologyCatalog catalog, CancellationToken ct = default)
    {
        var version = await catalog.GetVersionAsync(ct);
        var snapshot = _snapshot;
        if (snapshot is not null && snapshot.Version == version)
            return snapshot;

        snapshot = new OntologySnapshot(
            version,
            await catalog.GetClassHierarchyAsync(ct),
            await LoadLabelsAsync(catalog, ct));
        _snapshot = snapshot;
        return snapshot;
    }

    /// <summary>
    /// Predicate IRI → label. A predicate declared by several ontologies takes the first label in
    /// ontology order; one without any label its IRI's local name.
    /// </summary>
    private static async Task<IReadOnlyDictionary<string, string>> LoadLabelsAsync(IOntologyCatalog catalog, CancellationToken ct)
    {
        var predicates = await catalog.GetPredicatesAsync(ct);
        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var predicate in predicates.GroupBy(p => p.Uri, StringComparer.Ordinal))
        {
            labels[predicate.Key] = predicate.Select(p => p.Label).FirstOrDefault(l => !string.IsNullOrEmpty(l))
                ?? OntologySnapshot.LocalName(predicate.Key);
        }
        return labels;
    }
}

/// <summary>The class hierarchy and the predicate labels at one projection version. Immutable.</summary>
/// <param name="Version">The projection version the content was loaded at.</param>
/// <param name="Hierarchy">The class hierarchy of all ontologies.</param>
/// <param name="Labels">Predicate IRI → display label.</param>
public sealed record OntologySnapshot(
    OntologyProjectionVersion Version,
    OntologyClassHierarchy Hierarchy,
    IReadOnlyDictionary<string, string> Labels)
{
    /// <summary>The label of a predicate; the local name of its IRI if no ontology declares it.</summary>
    /// <param name="predicateUri">The IRI of the predicate.</param>
    public string LabelOf(string predicateUri) =>
        Labels.TryGetValue(predicateUri, out var label) ? label : LocalName(predicateUri);

    /// <summary>The part of an IRI after the last <c>#</c> or, without one, after the last <c>/</c>.</summary>
    /// <param name="uri">The IRI.</param>
    public static string LocalName(string uri)
    {
        var hash = uri.LastIndexOf('#');
        if (hash >= 0)
            return uri[(hash + 1)..];
        var slash = uri.LastIndexOf('/');
        return slash >= 0 ? uri[(slash + 1)..] : uri;
    }
}
