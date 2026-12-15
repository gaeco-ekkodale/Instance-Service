// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gremlin.Net.Process.Traversal;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Repositories;
using Gaeco.Instance.Infrastructure.Repositories;
using Gaeco.Instance.Infrastructure.Tests.TestUtils;
using Gaeco.Instance.Infrastructure.Tests.TestUtils.Collection;
using Gaeco.Instance.Infrastructure.Tests.TestUtils.Fixtures;
using Microsoft.EntityFrameworkCore;
using Shouldly;

namespace Gaeco.Instance.Infrastructure.Tests.Repositories.InstanceRepositoryTests;

/// <summary>
/// A deleted use case lets go of its instances and relations in steps of a given size; what no other
/// use case holds is deleted from both stores, what another one holds stays.
/// </summary>
[Collection(nameof(DatabaseTestCollection))]
[Trait("Category", "Integration")]
public class DeleteInstancesOfUseCase : IAsyncLifetime
{
    private readonly GraphTraversalSource g;

    // PostgreSQL rather than the collection's in-memory DbContext: the metadata rows are deleted with
    // ExecuteDelete, which needs a relational provider.
    private string connectionString = string.Empty;
    private DbContextOptions<InstanceServiceDbContext> options = null!;
    private InstanceServiceDbContext dbContext = null!;
    private GremlinInstanceRepository instanceRepository = null!;

    // The graph is shared by the collection, so every test uses its own use cases and classification.
    private readonly Guid deletedUseCase = Guid.NewGuid();
    private readonly Guid keptUseCase = Guid.NewGuid();
    private readonly string classification = $"class-{Guid.NewGuid()}";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public DeleteInstancesOfUseCase(ArcadeDbDatabaseFixture graphFixture)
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
    public async Task When_CalledUntilNoneIsLeft_Then_TheInstancesOfTheUseCaseGoInSteps_WithTheirRelations()
    {
        // Arrange: five instances of the deleted use case, one related to an instance that stays.
        var ids = Enumerable.Range(0, 5).Select(_ => Guid.NewGuid().ToString()).ToList();
        foreach (var id in ids)
            await instanceRepository.CreateInstance("deleted", classification, [], id, deletedUseCase);
        var kept = Guid.NewGuid().ToString();
        await instanceRepository.CreateInstance("kept", classification, [], kept, keptUseCase);
        var relation = new InstanceRelation { SubjectId = ids[0], ObjectId = kept, PredicateUri = "RELATES_TO" };
        await instanceRepository.CreateRelations(relation);
        await instanceRepository.Hold(deletedUseCase, relation);

        // Act
        var first = await instanceRepository.DeleteInstancesOfUseCase(deletedUseCase, null, 2, Ct);
        var second = await instanceRepository.DeleteInstancesOfUseCase(deletedUseCase, null, 2, Ct);
        var third = await instanceRepository.DeleteInstancesOfUseCase(deletedUseCase, null, 2, Ct);
        var fourth = await instanceRepository.DeleteInstancesOfUseCase(deletedUseCase, null, 2, Ct);
        var relations = await instanceRepository.DeleteRelationsOfUseCase(deletedUseCase, null, 10, Ct);

        // Assert
        first.Removed.Count.ShouldBe(2);
        second.Removed.Count.ShouldBe(2);
        third.Removed.Count.ShouldBe(1);
        fourth.ShouldBe(UseCaseRemoval.None);
        first.Removed.Concat(second.Removed).Concat(third.Removed).ShouldBe(ids, ignoreOrder: true);
        first.Deleted.Concat(second.Deleted).Concat(third.Deleted).ShouldBe(ids, ignoreOrder: true);

        // The relation went with its subject.
        relations.Removed.ShouldBe(0);
        var left = await g.V().Has("Instance", "ClassificationId", classification).Values<string>("Id")
            .Promise(t => t.ToList(), Ct);
        left.ShouldBe([kept]);
        (await dbContext.InstanceMetadata.AsNoTracking().Select(m => m.Id).ToListAsync(Ct)).ShouldBe([kept]);
        (await dbContext.InstanceMemberships.AsNoTracking().Select(m => m.UseCaseId).ToListAsync(Ct)).ShouldBe([keptUseCase]);
        (await dbContext.RelationMemberships.AnyAsync(Ct)).ShouldBeFalse();
        (await g.V().Has("Instance", "Id", kept).BothE().Count().Promise(t => t.Next(), Ct)).ShouldBe(0);
    }

    [Fact]
    public async Task When_AnotherUseCaseHoldsTheInstances_Then_TheyStay_AndOnlyTheRelationsNoOneElseHoldsGo()
    {
        // Arrange: two instances both use cases hold, with two relations between them: the deleted
        // use case holds both, the other one only the second.
        var subject = Guid.NewGuid().ToString();
        var target = Guid.NewGuid().ToString();
        await instanceRepository.CreateInstance("subject", classification, [], subject, deletedUseCase);
        await instanceRepository.CreateInstance("object", classification, [], target, deletedUseCase);
        instanceRepository.StageMembership(keptUseCase, subject, holds: true);
        instanceRepository.StageMembership(keptUseCase, target, holds: true);
        var onlyDeleted = new InstanceRelation { SubjectId = subject, ObjectId = target, PredicateUri = "ONLY_DELETED" };
        var shared = new InstanceRelation { SubjectId = subject, ObjectId = target, PredicateUri = "SHARED" };
        await instanceRepository.CreateRelations(onlyDeleted, shared);
        await instanceRepository.Hold(deletedUseCase, onlyDeleted, shared);
        await instanceRepository.Hold(keptUseCase, shared);

        // Act
        var instances = await instanceRepository.DeleteInstancesOfUseCase(deletedUseCase, null, 10, Ct);
        var relations = await instanceRepository.DeleteRelationsOfUseCase(deletedUseCase, null, 10, Ct);
        var nothingLeft = await instanceRepository.DeleteRelationsOfUseCase(deletedUseCase, null, 10, Ct);

        // Assert
        instances.Removed.ShouldBe([subject, target], ignoreOrder: true);
        instances.Deleted.ShouldBeEmpty();
        relations.Removed.ShouldBe(2);
        relations.Deleted.ShouldBe([(subject, "ONLY_DELETED", target)]);
        nothingLeft.Removed.ShouldBe(0);

        (await g.V().Has("Instance", "ClassificationId", classification).Count().Promise(t => t.Next(), Ct)).ShouldBe(2);
        (await g.V().Has("Instance", "Id", subject).OutE().Label().Promise(t => t.ToList(), Ct)).ShouldBe(["SHARED"]);
        (await dbContext.InstanceMetadata.CountAsync(Ct)).ShouldBe(2);
        (await instanceRepository.GetMemberships([subject, target], Ct)).Values
            .ShouldAllBe(useCases => useCases.Keys.SequenceEqual(new[] { keptUseCase }));
        (await dbContext.RelationMemberships.AsNoTracking().Select(m => m.UseCaseId + " " + m.PredicateUri).ToListAsync(Ct))
            .ShouldBe([$"{keptUseCase} SHARED"]);
    }

    [Fact]
    public async Task When_AVertexIsGoneAlready_Then_ItsMetadataIsDeletedAnyway()
    {
        // Arrange: what a step interrupted between the two stores leaves behind.
        var id = Guid.NewGuid().ToString();
        await instanceRepository.CreateInstance("half", classification, [], id, deletedUseCase);
        await g.V().Has("Instance", "Id", id).Drop().Promise(t => t.Iterate(), Ct);

        // Act
        var deleted = await instanceRepository.DeleteInstancesOfUseCase(deletedUseCase, null, 10, Ct);

        // Assert
        deleted.Removed.ShouldBe([id]);
        (await dbContext.InstanceMetadata.AnyAsync(Ct)).ShouldBeFalse();
        (await dbContext.InstanceMemberships.AnyAsync(Ct)).ShouldBeFalse();
    }
}
