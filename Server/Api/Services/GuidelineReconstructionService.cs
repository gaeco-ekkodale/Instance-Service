// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Diagnostics.CodeAnalysis;
using Gaeco.Guideline.Contracts;
using Gaeco.Guideline.Projection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using ClassificationSummary = Gaeco.Instance.Domain.Models.ClassificationSummary;

namespace Gaeco.Instance.Api.Services;

/// <summary>
/// Reads the guideline projection (<c>Gaeco.Guideline.Projection</c>) in the shape the API presents
/// it, cached in memory.
/// </summary>
public interface IGuidelineReconstructionService
{
    /// <summary>
    /// Returns a cached classification-id → name map, for hot paths that only need the display name.
    /// </summary>
    Task<IReadOnlyDictionary<string, string>> GetClassificationNamesAsync(CancellationToken ct = default);

    /// <summary>
    /// Returns cached classification summaries (id, name, guideline name), one per guideline and
    /// classification, ordered by guideline name and identifier. The guideline name disambiguates
    /// same-named entries in the classification picker.
    /// </summary>
    Task<IReadOnlyList<ClassificationSummary>> GetClassificationSummariesAsync(CancellationToken ct = default);

    /// <summary>
    /// Returns a single classification with its classification properties in guideline order, cached;
    /// <c>null</c> if no guideline defines it.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item>Classification properties without identifier are left out; of duplicates (IFC repeats
    /// some) only the first is kept.</item>
    /// <item>A property or property set without identifier is dropped from its classification
    /// property: values are stored under the property identifier, and a set needs one to group by.</item>
    /// </list>
    /// </remarks>
    Task<ClassificationContent?> GetClassificationAsync(string classificationId, CancellationToken ct = default);
}

/// <inheritdoc/>
/// <remarks>
/// Each cache entry carries the projection version it was read at: the number of guidelines and
/// their latest <c>updated_at</c>, which moves with every applied event. An entry of another version
/// is read again and replaced. The version comes from the database rather than from a projection
/// hook, because a hook runs before the commit and only on the replica that consumed the event. It
/// is read once per scope (request), so the graph and bulk metadata reads are served from memory.
/// </remarks>
public class GuidelineReconstructionService(
    IGuidelineCatalog catalog,
    IGuidelineQueries queries,
    IMemoryCache cache) : IGuidelineReconstructionService
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(5);

    private string? _version;

    /// <inheritdoc/>
    public async Task<IReadOnlyDictionary<string, string>> GetClassificationNamesAsync(CancellationToken ct = default)
    {
        const string key = "GUIDELINE_CLASSIFICATION_NAMES";
        var version = await VersionAsync(ct);
        if (TryGetCached(key, version, out IReadOnlyDictionary<string, string>? cached))
            return cached;

        // An identifier repeated across guidelines takes its name from the guideline the catalog
        // reads content from: the smallest id.
        var rows = await queries.Classifications
            .OrderBy(c => c.GuidelineId)
            .Select(c => new { c.Identifier, c.Name })
            .ToListAsync(ct);

        var names = new Dictionary<string, string>(rows.Count, StringComparer.Ordinal);
        foreach (var row in rows)
            names.TryAdd(row.Identifier, row.Name ?? string.Empty);

        Cache(key, version, (IReadOnlyDictionary<string, string>)names);
        return names;
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<ClassificationSummary>> GetClassificationSummariesAsync(CancellationToken ct = default)
    {
        const string key = "GUIDELINE_CLASSIFICATION_SUMMARIES";
        var version = await VersionAsync(ct);
        if (TryGetCached(key, version, out IReadOnlyList<ClassificationSummary>? cached))
            return cached;

        var summaries = (await catalog.GetClassificationsAsync(cancellationToken: ct))
            .Select(c => new ClassificationSummary(c.Identifier, c.Name ?? string.Empty, c.GuidelineName))
            .ToList();

        Cache(key, version, (IReadOnlyList<ClassificationSummary>)summaries);
        return summaries;
    }

    /// <inheritdoc/>
    public async Task<ClassificationContent?> GetClassificationAsync(string classificationId, CancellationToken ct = default)
    {
        var key = $"GUIDELINE_CLASSIFICATION::{classificationId}";
        var version = await VersionAsync(ct);
        if (TryGetCached(key, version, out ClassificationContent? cached))
            return cached;

        var content = await catalog.FindClassificationAsync(classificationId, ct);
        if (content is null)
        {
            // Not cached; an entry of an earlier version is stale.
            cache.Remove(key);
            return null;
        }

        var result = content with { Properties = ForApi(content.Properties ?? []) };
        Cache(key, version, result);
        return result;
    }

    /// <summary>
    /// The classification properties as the API presents them, see
    /// <see cref="IGuidelineReconstructionService.GetClassificationAsync"/>.
    /// </summary>
    private static List<ClassificationPropertyContent> ForApi(IEnumerable<ClassificationPropertyContent> classificationProperties)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<ClassificationPropertyContent>();

        foreach (var classificationProperty in classificationProperties)
        {
            if (string.IsNullOrEmpty(classificationProperty.Identifier) || !seen.Add(classificationProperty.Identifier))
                continue;

            result.Add(classificationProperty with
            {
                Property = string.IsNullOrEmpty(classificationProperty.Property?.Identifier) ? null : classificationProperty.Property,
                PropertySet = string.IsNullOrEmpty(classificationProperty.PropertySet?.Identifier) ? null : classificationProperty.PropertySet
            });
        }

        return result;
    }

    /// <summary>The projection version the cache entries carry, read once per scope.</summary>
    private async Task<string> VersionAsync(CancellationToken ct)
    {
        if (_version is not null)
            return _version;

        // Classifications as well: they change without their guideline's header, e.g. in a rebuild.
        var (guidelines, guidelinesAt) = await LatestAsync(queries.Guidelines.Select(g => g.UpdatedAt), ct);
        var (classifications, classificationsAt) = await LatestAsync(queries.Classifications.Select(c => c.UpdatedAt), ct);
        return _version = $"{guidelines}:{guidelinesAt}:{classifications}:{classificationsAt}";
    }

    /// <summary>How many rows there are and the ticks of the latest change, in one query.</summary>
    private static async Task<(long Count, long Ticks)> LatestAsync(IQueryable<DateTimeOffset> updates, CancellationToken ct)
    {
        var latest = await updates
            .GroupBy(_ => 1)
            .Select(g => new { Count = g.LongCount(), Latest = g.Max() })
            .FirstOrDefaultAsync(ct);

        return latest is null ? (0, 0) : (latest.Count, latest.Latest.UtcTicks);
    }

    /// <summary>The value cached under <paramref name="key"/>, if it was read at <paramref name="version"/>.</summary>
    private bool TryGetCached<T>(string key, string version, [NotNullWhen(true)] out T? value) where T : class
    {
        value = cache.TryGetValue(key, out Versioned<T>? entry) && entry?.Version == version ? entry.Value : null;
        return value is not null;
    }

    /// <summary>Caches <paramref name="value"/> under <paramref name="key"/>, replacing the entry of any other version.</summary>
    private void Cache<T>(string key, string version, T value) where T : class =>
        cache.Set(key, new Versioned<T>(version, value), new MemoryCacheEntryOptions
        {
            // Frees entries nobody reads any more.
            AbsoluteExpirationRelativeToNow = CacheDuration
        });

    /// <summary>A cached value with the version of the projection it was read at.</summary>
    private sealed record Versioned<T>(string Version, T Value);
}
