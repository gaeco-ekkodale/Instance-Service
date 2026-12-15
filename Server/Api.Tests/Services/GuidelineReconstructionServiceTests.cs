// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Guideline.Contracts;
using Gaeco.Guideline.Projection;
using Gaeco.Instance.Api.Services;
using Gaeco.Instance.Api.Tests.TestData;
using Gaeco.Instance.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;
using static Gaeco.Instance.Api.Tests.TestData.GuidelineEvents;
using ClassificationSummary = Gaeco.Instance.Domain.Models.ClassificationSummary;

namespace Gaeco.Instance.Api.Tests.Services;

/// <summary>
/// Runs guideline events through the real projection and checks what the reconstruction returns,
/// e.g. that <see cref="GuidelineContents.EveryKind"/> comes back exactly as the endpoint tests feed it.
/// </summary>
public sealed class GuidelineReconstructionServiceTests : IAsyncLifetime
{
    private GuidelineProjectionDatabase _database = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _database = await GuidelineProjectionDatabase.CreateAsync(
        services => services.AddScoped<IGuidelineReconstructionService, GuidelineReconstructionService>());

    public ValueTask DisposeAsync() => _database.DisposeAsync();

    [Fact]
    public async Task A_classification_of_every_kind_reads_back_exactly_as_the_endpoint_tests_feed_it()
    {
        const string building = "https://ibpdi.datacat.org/class/Building";
        await _database.ApplyAsync(Header(GuidelineA, "IBPDI"), Upserted(GuidelineA, GuidelineContents.EveryKind(building)));

        var read = await ReadAsync(r => r.GetClassificationAsync(building, Ct));

        // Compared as event JSON: records compare their lists by reference.
        read.ShouldNotBeNull();
        GuidelineEventJson.Serialize(read).ShouldBe(GuidelineEventJson.Serialize(GuidelineContents.EveryKind(building)));
    }

    [Fact]
    public async Task Classification_properties_are_reduced_as_the_api_has_always_answered()
    {
        var common = new PropertySetContent { Identifier = "common", Name = "Common" };
        var status = new PropertyContent { Identifier = "status", Name = "Status" };
        await _database.ApplyAsync(Upserted(GuidelineA, new ClassificationContent
        {
            Identifier = "wall",
            Name = "Wall",
            Properties =
            [
                new ClassificationPropertyContent { Identifier = "status", SortNumber = 1, Property = status, PropertySet = common },
                // IFC lists classification properties more than once; the first one counts.
                new ClassificationPropertyContent { Identifier = "status", SortNumber = 2, Property = status, PropertySet = common with { Identifier = "other", Name = "Other" } },
                new ClassificationPropertyContent { Identifier = "", Property = new PropertyContent { Identifier = "nameless-cp" } },
                // Without identifiers (as in ISH): no key to store a value under, nothing to group by.
                new ClassificationPropertyContent
                {
                    Identifier = "unkeyed",
                    Property = new PropertyContent { Name = "Unkeyed" },
                    PropertySet = new PropertySetContent { Name = "Unkeyed set" }
                }
            ]
        }));

        var read = await ReadAsync(r => r.GetClassificationAsync("wall", Ct));

        read.ShouldNotBeNull();
        read.Properties!.Select(cp => cp.Identifier).ShouldBe(["status", "unkeyed"]);
        read.Properties![0].SortNumber.ShouldBe(1);
        read.Properties![0].PropertySet!.Identifier.ShouldBe("common");
        read.Properties![1].Property.ShouldBeNull();
        read.Properties![1].PropertySet.ShouldBeNull();

        // The package itself keeps everything the event carried.
        await using var scope = _database.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<IGuidelineCatalog>().GetPropertiesAsync("wall", Ct)).Count.ShouldBe(4);
    }

    [Fact]
    public async Task An_unknown_classification_is_null()
    {
        (await ReadAsync(r => r.GetClassificationAsync("missing", Ct))).ShouldBeNull();
    }

    [Fact]
    public async Task Names_and_summaries_cover_the_classifications_of_all_guidelines()
    {
        await _database.ApplyAsync(
            Header(GuidelineA, "IFC 4.3"),
            Header(GuidelineB, "IBPDI"),
            Upserted(GuidelineA, Wall()),
            Upserted(GuidelineB, new ClassificationContent { Identifier = "building", Name = "Building" }),
            Upserted(GuidelineB, new ClassificationContent { Identifier = "site" }));

        var names = await ReadAsync(r => r.GetClassificationNamesAsync(Ct));
        var summaries = await ReadAsync(r => r.GetClassificationSummariesAsync(Ct));

        names.ShouldBe(new Dictionary<string, string> { ["wall"] = "Wall", ["building"] = "Building", ["site"] = "" }, ignoreOrder: true);
        // Ordered by guideline name, then identifier.
        summaries.ShouldBe(
        [
            new ClassificationSummary("building", "Building", "IBPDI"),
            new ClassificationSummary("site", "", "IBPDI"),
            new ClassificationSummary("wall", "Wall", "IFC 4.3")
        ]);
    }

    [Fact]
    public async Task Every_applied_event_is_seen_by_the_next_read()
    {
        await _database.ApplyAsync(Upserted(GuidelineA, Wall()));
        (await ReadAsync(r => r.GetClassificationNamesAsync(Ct))).Keys.ShouldBe(["wall"]);
        (await ReadAsync(r => r.GetClassificationAsync("wall", Ct)))!.Name.ShouldBe("Wall");

        await _database.ApplyAsync(Upserted(GuidelineA, Wall() with { Name = "Wall (renamed)" }));
        (await ReadAsync(r => r.GetClassificationNamesAsync(Ct)))["wall"].ShouldBe("Wall (renamed)");
        (await ReadAsync(r => r.GetClassificationAsync("wall", Ct)))!.Name.ShouldBe("Wall (renamed)");

        await _database.ApplyAsync(Deleted(GuidelineA, "wall"));
        (await ReadAsync(r => r.GetClassificationNamesAsync(Ct))).ShouldBeEmpty();
        (await ReadAsync(r => r.GetClassificationSummariesAsync(Ct))).ShouldBeEmpty();
        (await ReadAsync(r => r.GetClassificationAsync("wall", Ct))).ShouldBeNull();
    }

    [Fact]
    public async Task Reads_are_served_from_the_cache_while_the_projection_is_unchanged()
    {
        await _database.ApplyAsync(Upserted(GuidelineA, Wall()));
        (await ReadAsync(r => r.GetClassificationAsync("wall", Ct)))!.Properties.ShouldNotBeEmpty();

        // Behind the projection's back, so its version does not move: only the cache still has them. No
        // event follows, so the reference counts this leaves stale do not matter.
        await using (var scope = _database.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<InstanceServiceDbContext>();
            await db.Database.ExecuteSqlRawAsync("DELETE FROM guideline_classification_property;", Ct);
        }

        (await ReadAsync(r => r.GetClassificationAsync("wall", Ct)))!.Properties.ShouldNotBeEmpty();
    }

    [Fact]
    public async Task The_cache_keeps_one_entry_per_key_however_often_the_projection_moves()
    {
        // A publication moves the version with every event; each read in between replaces the entry.
        for (var round = 1; round <= 3; round++)
        {
            await _database.ApplyAsync(Upserted(GuidelineA, Wall() with { Name = $"Wall {round}" }));

            (await ReadAsync(r => r.GetClassificationNamesAsync(Ct)))["wall"].ShouldBe($"Wall {round}");
            (await ReadAsync(r => r.GetClassificationSummariesAsync(Ct))).Single().Name.ShouldBe($"Wall {round}");
            (await ReadAsync(r => r.GetClassificationAsync("wall", Ct)))!.Name.ShouldBe($"Wall {round}");
        }

        CachedKeys().ShouldBe(
            ["GUIDELINE_CLASSIFICATION_NAMES", "GUIDELINE_CLASSIFICATION_SUMMARIES", "GUIDELINE_CLASSIFICATION::wall"],
            ignoreOrder: true);

        // A classification that is gone takes its entry with it.
        await _database.ApplyAsync(Deleted(GuidelineA, "wall"));
        (await ReadAsync(r => r.GetClassificationAsync("wall", Ct))).ShouldBeNull();
        CachedKeys().ShouldNotContain("GUIDELINE_CLASSIFICATION::wall");
    }

    private List<string> CachedKeys() =>
        [.. ((MemoryCache)_database.Services.GetRequiredService<IMemoryCache>()).Keys.OfType<string>()
            .Where(key => key.StartsWith("GUIDELINE_CLASSIFICATION", StringComparison.Ordinal))];

    /// <summary>Reads in a scope of its own, as one request would.</summary>
    private async Task<T> ReadAsync<T>(Func<IGuidelineReconstructionService, Task<T>> read)
    {
        await using var scope = _database.CreateScope();
        return await read(scope.ServiceProvider.GetRequiredService<IGuidelineReconstructionService>());
    }
}
