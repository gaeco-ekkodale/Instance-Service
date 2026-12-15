// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Graph;
using Gaeco.Instance.Infrastructure.Repositories;
using Gaeco.Instance.Infrastructure.Tests.TestUtils;
using Gaeco.Instance.Infrastructure.Tests.TestUtils.Collection;
using Gaeco.Instance.Infrastructure.Tests.TestUtils.Fixtures;
using Shouldly;

namespace Gaeco.Instance.Infrastructure.Tests.Repositories.InstanceRepositoryTests;

/// <summary>
/// What announcing the instances of a reactivated classification reads: their metadata, and every
/// relation they are an end of with the classifications of both ends.
/// </summary>
[Collection(nameof(DatabaseTestCollection))]
[Trait("Category", "Integration")]
public class Reactivation
{
    private readonly GremlinInstanceRepository instanceRepository;

    // Unique per test, so the shared database's other content does not count.
    private readonly string wall = $"Wall-{Guid.NewGuid()}";
    private readonly string door = $"Door-{Guid.NewGuid()}";
    private readonly string other = $"Other-{Guid.NewGuid()}";

    public Reactivation(ArcadeDbDatabaseFixture graphFixture, DbContextFixture dbContextFixture)
    {
        instanceRepository = new GremlinInstanceRepository(graphFixture.TraversalSource, dbContextFixture.DbContext, ArcadeDbDatabaseFixture.Http);
    }

    [Fact]
    public async Task When_TheMetadataOfClassificationsIsRead_Then_EveryInstanceOfThemComesWithItsValues()
    {
        // Arrange
        var first = await Create(wall, TestUseCases.A, ("height", "3"));
        var second = await Create(door, TestUseCases.B);
        await Create(other, TestUseCases.A);

        // Act
        var metadata = await instanceRepository.GetMetadataOfClassifications([wall, door], TestContext.Current.CancellationToken);

        // Assert
        metadata.Select(m => (m.Id, m.ClassificationId)).ShouldBe([(first, wall), (second, door)], ignoreOrder: true);
        (await instanceRepository.UseCasesHolding([wall, door], TestContext.Current.CancellationToken))
            .ShouldBe([TestUseCases.A, TestUseCases.B], ignoreOrder: true);
        metadata.Single(m => m.Id == first).Properties.ShouldBe(new Dictionary<string, string> { ["height"] = "3" });
    }

    [Fact]
    public async Task When_TheRelationsOfInstancesAreRead_Then_EachComesOnceWithBothClassifications()
    {
        // Arrange
        var w1 = await Create(wall, TestUseCases.A);
        var w2 = await Create(wall, TestUseCases.A);
        var d1 = await Create(door, TestUseCases.A);
        var o1 = await Create(other, TestUseCases.A);
        var o2 = await Create(other, TestUseCases.A);
        await instanceRepository.CreateRelations(
            new InstanceRelation { SubjectId = w1, ObjectId = d1, PredicateUri = "hasDoor" },
            new InstanceRelation { SubjectId = o1, ObjectId = w1, PredicateUri = "contains" },
            new InstanceRelation { SubjectId = w1, ObjectId = w2, PredicateUri = "adjacentTo" },
            new InstanceRelation { SubjectId = o1, ObjectId = o2, PredicateUri = "contains" });

        // Act
        var relations = await instanceRepository.GetRelations([w1, w2], TestContext.Current.CancellationToken);

        // Assert
        relations.ShouldBe(
        [
            new ClassifiedRelation(w1, wall, "hasDoor", d1, door),
            new ClassifiedRelation(o1, other, "contains", w1, wall),
            new ClassifiedRelation(w1, wall, "adjacentTo", w2, wall),
        ], ignoreOrder: true);
    }

    [Fact]
    public async Task When_NoInstanceIsGiven_Then_NoRelationIsRead()
    {
        (await instanceRepository.GetRelations([], TestContext.Current.CancellationToken)).ShouldBeEmpty();
    }

    private async Task<string> Create(string classificationId, Guid useCaseId, params (string Key, string Value)[] values)
    {
        var id = Guid.NewGuid().ToString();
        await instanceRepository.CreateInstance(id, classificationId, values.ToDictionary(v => v.Key, v => v.Value), id, useCaseId);
        return id;
    }
}
