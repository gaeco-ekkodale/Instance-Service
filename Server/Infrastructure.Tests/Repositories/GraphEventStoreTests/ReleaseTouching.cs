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
/// Deleted nodes release the parked relations that touch them at either end, many at once.
/// </summary>
public class ReleaseTouching : IAsyncLifetime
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
    public async Task When_ManyNodesAreDeleted_Then_TheRelationsAtEitherEndOfAnyOfThemAreReleased()
    {
        // Arrange: more IDs than one statement carries, the touched ones in different chunks.
        var deleted = Enumerable.Range(0, 1200).Select(i => $"n-{i}").ToList();
        await store.Park([Pending("n-3", "kept-1"), Pending("kept-2", "n-700"), Pending("n-1100", "n-5"), Pending("kept-1", "kept-2")], Ct);

        // Act
        await store.ReleaseTouching(deleted, Ct);

        // Assert
        (await ParkedAsync()).ShouldBe(["kept-1->kept-2"]);
    }

    private static PendingRelation Pending(string subjectId, string objectId) => new()
    {
        SubjectId = subjectId,
        PropertyUri = "RELATES_TO",
        ObjectId = objectId,
        UseCaseId = TestUseCases.A,
    };

    private Task<List<string>> ParkedAsync() =>
        dbContext.PendingRelations.AsNoTracking()
            .Select(r => r.SubjectId + "->" + r.ObjectId)
            .ToListAsync(Ct);
}
