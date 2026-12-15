// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Shouldly;
using Gaeco.Instance.Infrastructure.Repositories;
using Gaeco.Instance.Infrastructure.Tests.TestUtils;
using Gaeco.Instance.Infrastructure.Tests.TestUtils.Collection;
using Gaeco.Instance.Infrastructure.Tests.TestUtils.Fixtures;
using Gaeco.Instance.Domain.Repositories;
using Gremlin.Net.Process.Traversal;
using Gaeco.Instance.Domain.Models;
using Microsoft.EntityFrameworkCore;

namespace Gaeco.Instance.Infrastructure.Tests.Repositories.InstanceRepositoryTests;

/// <summary>
/// A classification that leaves the guidelines takes its instances with it, from both stores, and
/// reports them for the notifications a deletion owes.
/// </summary>
[Collection(nameof(DatabaseTestCollection))]
[Trait("Category", "Integration")]
public class DeleteInstancesByClassificationIds : IAsyncLifetime
{
    private readonly GraphTraversalSource g;

    // PostgreSQL rather than the collection's in-memory DbContext: the metadata rows are deleted with
    // ExecuteDelete, which needs a relational provider, and the rollback test needs real transactions.
    private string connectionString = string.Empty;
    private DbContextOptions<InstanceServiceDbContext> options = null!;
    private InstanceServiceDbContext dbContext = null!;
    private GremlinInstanceRepository instanceRepository = null!;

    // The graph is shared by the collection, so every test uses its own classifications.
    private readonly string removed = $"removed-{Guid.NewGuid()}";
    private readonly string kept = $"kept-{Guid.NewGuid()}";

    public DeleteInstancesByClassificationIds(ArcadeDbDatabaseFixture graphFixture)
    {
        g = graphFixture.TraversalSource;
    }

    public async ValueTask InitializeAsync()
    {
        connectionString = await PostgresDatabaseFixture.CreateDatabaseAsync();
        options = new DbContextOptionsBuilder<InstanceServiceDbContext>().UseNpgsql(connectionString).Options;
        dbContext = new InstanceServiceDbContext(options);
        instanceRepository = new GremlinInstanceRepository(g, dbContext, ArcadeDbDatabaseFixture.Http);
    }

    public async ValueTask DisposeAsync()
    {
        await dbContext.DisposeAsync();
        await PostgresDatabaseFixture.DropDatabaseAsync(connectionString);
    }

    [Fact]
    public async Task When_InstancesExist_Then_OnlyThoseOfTheClassificationAreRemoved_AndReportedWithTheirUseCase()
    {
        // Arrange
        var first = Guid.NewGuid().ToString();
        var second = Guid.NewGuid().ToString();
        var other = Guid.NewGuid().ToString();
        await instanceRepository.CreateInstance("first", removed, [], first, TestUseCases.A);
        await instanceRepository.CreateInstance("second", removed, [], second, TestUseCases.B);
        await instanceRepository.CreateInstance("other", kept, [], other, TestUseCases.A);
        await instanceRepository.CreateRelations(new InstanceRelation { SubjectId = first, ObjectId = other, PredicateUri = "RELATES_TO" });

        // Act
        var deleted = await instanceRepository.DeleteInstancesByClassificationIds([removed]);

        // Assert
        deleted.ShouldBe([new DeletedInstance(first, TestUseCases.A), new DeletedInstance(second, TestUseCases.B)], ignoreOrder: true);

        (await VertexCount(removed)).ShouldBe(0);
        (await VertexCount(kept)).ShouldBe(1);
        dbContext.InstanceMetadata.Where(m => m.ClassificationId == removed).ShouldBeEmpty();
        dbContext.InstanceMetadata.Single(m => m.ClassificationId == kept).Id.ShouldBe(other);

        var edgeCount = await g.E().HasLabel("RELATES_TO").Count().Promise(t => t.Next(), TestContext.Current.CancellationToken);
        edgeCount.ShouldBe(0);
    }

    [Fact]
    public async Task When_AVertexHasNoMetadata_Then_ItIsRemovedAnyway()
    {
        // Arrange: what an interrupted write leaves behind.
        var orphan = Guid.NewGuid().ToString();
        await g.AddV("Instance")
            .Property("Id", orphan)
            .Property("Name", "orphan")
            .Property("ClassificationId", removed)
            .Promise(t => t.Iterate(), TestContext.Current.CancellationToken);

        // Act
        var deleted = await instanceRepository.DeleteInstancesByClassificationIds([removed]);

        // Assert
        deleted.ShouldBe([new DeletedInstance(orphan, null)]);
        (await VertexCount(removed)).ShouldBe(0);
    }

    [Fact]
    public async Task When_CalledAgain_Then_NothingMoreIsDeleted()
    {
        // Arrange
        await instanceRepository.CreateInstance("first", removed, [], Guid.NewGuid().ToString(), TestUseCases.A);
        await instanceRepository.DeleteInstancesByClassificationIds([removed]);

        // Act
        var deleted = await instanceRepository.DeleteInstancesByClassificationIds([removed]);

        // Assert
        deleted.ShouldBeEmpty();
    }

    /// <summary>
    /// Inside a transaction the vertices go at once, the metadata rows only with the commit, so a
    /// retry after a rollback still finds the rows and their use case.
    /// </summary>
    [Fact]
    public async Task When_TheSurroundingTransactionRollsBack_Then_TheRetryFindsTheMetadataAndReportsTheInstanceAgain()
    {
        // Arrange
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid().ToString();
        await using (var setup = new InstanceServiceDbContext(options))
            await new GremlinInstanceRepository(g, setup, ArcadeDbDatabaseFixture.Http).CreateInstance("first", removed, [], id, TestUseCases.A);

        // Act: a first attempt whose transaction is rolled back, then the retry that commits.
        IReadOnlyList<DeletedInstance> firstAttempt;
        await using (var attempt = new InstanceServiceDbContext(options))
        {
            await using var transaction = await attempt.Database.BeginTransactionAsync(ct);
            firstAttempt = await new GremlinInstanceRepository(g, attempt, ArcadeDbDatabaseFixture.Http).DeleteInstancesByClassificationIds([removed]);
            await transaction.RollbackAsync(ct);
        }

        int rowsAfterRollback;
        await using (var check = new InstanceServiceDbContext(options))
            rowsAfterRollback = await check.InstanceMetadata.CountAsync(m => m.ClassificationId == removed, ct);

        IReadOnlyList<DeletedInstance> retry;
        await using (var attempt = new InstanceServiceDbContext(options))
        {
            await using var transaction = await attempt.Database.BeginTransactionAsync(ct);
            retry = await new GremlinInstanceRepository(g, attempt, ArcadeDbDatabaseFixture.Http).DeleteInstancesByClassificationIds([removed]);
            await transaction.CommitAsync(ct);
        }

        // Assert
        firstAttempt.ShouldBe([new DeletedInstance(id, TestUseCases.A)]);
        rowsAfterRollback.ShouldBe(1);
        retry.ShouldBe([new DeletedInstance(id, TestUseCases.A)]);
        (await VertexCount(removed)).ShouldBe(0);
        await using (var check = new InstanceServiceDbContext(options))
            (await check.InstanceMetadata.CountAsync(m => m.ClassificationId == removed, ct)).ShouldBe(0);
    }

    private Task<long> VertexCount(string classificationId) =>
        g.V().Has("Instance", "ClassificationId", classificationId).Count()
            .Promise(t => t.Next(), TestContext.Current.CancellationToken);
}
