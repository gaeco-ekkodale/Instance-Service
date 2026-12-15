// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Domain.Models.Graph;
using Gaeco.Instance.Infrastructure.Repositories;
using Gaeco.Instance.Infrastructure.Tests.TestUtils;
using Gaeco.Instance.Infrastructure.Tests.TestUtils.Fixtures;
using Microsoft.EntityFrameworkCore;
using Shouldly;

namespace Gaeco.Instance.Infrastructure.Tests.Repositories.GraphEventStoreTests;

/// <summary>
/// Deleted relations release their parked claims, many at once and exactly those.
/// </summary>
public class Release : IAsyncLifetime
{
    private string connectionString = string.Empty;
    private InstanceServiceDbContext dbContext = null!;
    private GraphEventStore store = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        connectionString = await PostgresDatabaseFixture.CreateDatabaseAsync();
        dbContext = PostgresDatabaseFixture.CreateContext(connectionString);
        store = new GraphEventStore(dbContext);
    }

    public async ValueTask DisposeAsync()
    {
        await dbContext.DisposeAsync();
        await PostgresDatabaseFixture.DropDatabaseAsync(connectionString);
    }

    [Fact]
    public async Task When_ManyRelationsAreDeleted_Then_ExactlyTheirClaimsAreReleased()
    {
        // Arrange: claims that share a subject, a predicate or an object with a deleted relation.
        await store.Park([Pending("a", "HAS", "b"), Pending("a", "OWNS", "b"), Pending("a", "HAS", "c"), Pending("d", "HAS", "b")], Ct);
        var deleted = Enumerable.Range(0, 1200).Select(i => ($"n-{i}", "HAS", "x")).ToList();
        deleted.Add(("a", "HAS", "b"));
        deleted.Add(("d", "HAS", "b"));
        deleted.Add(("e", "HAS", "f"));

        // Act
        await store.Release(deleted, Ct);

        // Assert
        (await ParkedAsync()).ShouldBe(["a-OWNS->b", "a-HAS->c"], ignoreOrder: true);
    }

    private static PendingRelation Pending(string subjectId, string propertyUri, string objectId) => new()
    {
        SubjectId = subjectId,
        PropertyUri = propertyUri,
        ObjectId = objectId,
        UseCaseId = TestUseCases.A,
    };

    private Task<List<string>> ParkedAsync() =>
        dbContext.PendingRelations.AsNoTracking()
            .Select(r => r.SubjectId + "-" + r.PropertyUri + "->" + r.ObjectId)
            .ToListAsync(Ct);
}
