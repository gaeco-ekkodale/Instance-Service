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
/// A batch parks its relations together and reads the relations parked at its nodes together.
/// </summary>
public class BulkParking : IAsyncLifetime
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
    public async Task When_RelationsAreParkedTogether_Then_OneParkedAlreadyIsNotParkedTwice()
    {
        // Arrange
        await store.Park([Pending("a", "b")], Ct);

        // Act
        await store.Park([Pending("a", "b"), Pending("a", "c"), Pending("a", "c")], Ct);

        // Assert
        (await dbContext.PendingRelations.AsNoTracking().Select(r => r.SubjectId + "->" + r.ObjectId).OrderBy(r => r).ToListAsync(Ct))
            .ShouldBe(["a->b", "a->c"]);
    }

    [Fact]
    public async Task When_TheRelationsAtManyNodesAreRead_Then_EveryRelationTouchingAnyOfThemComesOnce()
    {
        // Arrange: more IDs than one statement carries, the touched ones in different chunks.
        var nodes = Enumerable.Range(0, 1200).Select(i => $"n-{i}").ToList();
        await store.Park([Pending("n-3", "kept-1"), Pending("kept-2", "n-700"), Pending("n-1100", "n-5"), Pending("kept-1", "kept-2")], Ct);

        // Act
        var waiting = await store.WaitingFor(nodes, Ct);

        // Assert
        waiting.Select(r => r.SubjectId + "->" + r.ObjectId).Order().ShouldBe(["kept-2->n-700", "n-1100->n-5", "n-3->kept-1"]);
    }

    private static PendingRelation Pending(string subjectId, string objectId) => new()
    {
        SubjectId = subjectId,
        PropertyUri = "RELATES_TO",
        ObjectId = objectId,
        UseCaseId = TestUseCases.A,
    };
}
