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
using Gaeco.Instance.Domain.Models.Graph;
using Gaeco.Instance.Infrastructure.Repositories;
using Gaeco.Instance.Infrastructure.Tests.TestUtils;
using Gaeco.Instance.Infrastructure.Tests.TestUtils.Collection;
using Gaeco.Instance.Infrastructure.Tests.TestUtils.Fixtures;
using Shouldly;

namespace Gaeco.Instance.Infrastructure.Tests.Repositories.InstanceRepositoryTests;

/// <summary>
/// The parts of a graph read instead of the whole: counts per classification and between
/// classifications, the neighbourhood of an instance, and the search by name.
/// </summary>
[Collection(nameof(DatabaseTestCollection))]
[Trait("Category", "Integration")]
public class GraphParts
{
    private readonly GremlinInstanceRepository instanceRepository;

    // Unique per test, so the shared database's other content does not count.
    private readonly string building = $"Building-{Guid.NewGuid()}";
    private readonly string storey = $"Storey-{Guid.NewGuid()}";
    private readonly string space = $"Space-{Guid.NewGuid()}";
    private readonly string hidden = $"Hidden-{Guid.NewGuid()}";

    private static readonly Guid UseCase = Guid.Parse("0e5ac0de-0000-4000-8000-000000000001");

    public GraphParts(ArcadeDbDatabaseFixture graphFixture, DbContextFixture dbContextFixture)
    {
        instanceRepository = new GremlinInstanceRepository(graphFixture.TraversalSource, dbContextFixture.DbContext, ArcadeDbDatabaseFixture.Http);
    }

    [Fact]
    public async Task When_Counted_Then_EachClassificationHasItsInstancesAndEachPairItsRelations()
    {
        // Arrange
        var (riverside, storeys, _) = await BuildingWithStoreysAndSpaces();

        // Act
        var instances = await instanceRepository.CountInstances(UseCase, [building, storey, space]);
        var links = await instanceRepository.CountRelations(UseCase, [building, storey, space]);

        // Assert
        instances.ShouldBe(new Dictionary<string, int> { [building] = 1, [storey] = 2, [space] = 3 }, ignoreOrder: true);
        links.ShouldBe(
        [
            new ClassLink(building, "hasStorey", storey, 2),
            new ClassLink(storey, "hasSpace", space, 3),
        ], ignoreOrder: true);
    }

    [Fact]
    public async Task When_AClassificationIsLeftOut_Then_ItsRelationsAreNotCounted()
    {
        // Arrange
        await BuildingWithStoreysAndSpaces();

        // Act
        var links = await instanceRepository.CountRelations(UseCase, [building, storey]);

        // Assert
        links.ShouldBe([new ClassLink(building, "hasStorey", storey, 2)]);
    }

    [Fact]
    public async Task When_TheClassificationsTakeSeveralLookups_Then_TheRelationsBetweenThemAreCounted()
    {
        // Arrange: a chain with a classification per instance, so that relations cross lookups.
        var chain = new List<string>();
        for (var i = 0; i < 60; i++)
            chain.Add(await instanceRepository.CreateInstance(UseCase, $"storey {i}", $"Storey {i}", []));
        await instanceRepository.CreateRelations([.. chain.Zip(chain.Skip(1),
            (below, above) => new InstanceRelation { SubjectId = above, ObjectId = below, PredicateUri = "above" })]);
        await instanceRepository.Hold(UseCase, [.. chain.Zip(chain.Skip(1),
            (below, above) => new InstanceRelation { SubjectId = above, ObjectId = below, PredicateUri = "above" })]);

        // Act: the first one left out.
        var links = await instanceRepository.CountRelations(UseCase, [.. Enumerable.Range(1, 59).Select(i => $"Storey {i}")]);

        // Assert
        links.ShouldBe(
            [.. Enumerable.Range(2, 58).Select(i => new ClassLink($"Storey {i}", "above", $"Storey {i - 1}", 1))], ignoreOrder: true);
    }

    [Fact]
    public async Task When_TheNeighbourhoodIsRead_Then_TheInstanceComesWithItsNeighboursAndTheRelationsToThem()
    {
        // Arrange
        var (riverside, storeys, _) = await BuildingWithStoreysAndSpaces();

        // Act
        var neighbourhood = await instanceRepository.GetNeighbourhood(UseCase, storeys[0], [building, storey, space], limit: 10);

        // Assert
        neighbourhood.ShouldNotBeNull();
        neighbourhood.Center.Id.ShouldBe(storeys[0]);
        neighbourhood.NeighbourCount.ShouldBe(3);
        neighbourhood.Neighbours.Select(n => n.Name).ShouldBe(["RIVERSIDE", "Space 1", "Space 2"]);
        neighbourhood.Relations.Select(r => (r.SubjectId, r.PredicateUri)).ShouldBe(
            [(riverside, "hasStorey"), (storeys[0], "hasSpace"), (storeys[0], "hasSpace")], ignoreOrder: true);
    }

    [Fact]
    public async Task When_TheNeighbourhoodIsLimited_Then_TheRestIsOnlyCounted()
    {
        // Arrange
        var (_, storeys, _) = await BuildingWithStoreysAndSpaces();

        // Act
        var neighbourhood = await instanceRepository.GetNeighbourhood(UseCase, storeys[0], [building, storey, space], limit: 1);

        // Assert
        neighbourhood!.NeighbourCount.ShouldBe(3);
        neighbourhood.Neighbours.ShouldHaveSingleItem().Name.ShouldBe("RIVERSIDE");
        neighbourhood.Relations.ShouldHaveSingleItem().PredicateUri.ShouldBe("hasStorey");
    }

    [Fact]
    public async Task When_NeighboursAreOfAClassificationLeftOut_Then_TheyAreNotPartOfIt()
    {
        // Arrange
        var (_, storeys, _) = await BuildingWithStoreysAndSpaces();

        // Act
        var neighbourhood = await instanceRepository.GetNeighbourhood(UseCase, storeys[0], [building, storey], limit: 10);

        // Assert
        neighbourhood!.NeighbourCount.ShouldBe(1);
        neighbourhood.Neighbours.ShouldHaveSingleItem().Name.ShouldBe("RIVERSIDE");
    }

    [Fact]
    public async Task When_TheInstanceIsOfAClassificationLeftOut_Then_ThereIsNoNeighbourhood()
    {
        // Arrange
        var (riverside, _, _) = await BuildingWithStoreysAndSpaces();

        // Act
        var neighbourhood = await instanceRepository.GetNeighbourhood(UseCase, riverside, [storey, space], limit: 10);

        // Assert
        neighbourhood.ShouldBeNull();
    }

    [Fact]
    public async Task When_Searched_Then_TheNamesContainingTheTextAreFound_OrderedByName()
    {
        // Arrange
        var (_, storeys, spaces) = await BuildingWithStoreysAndSpaces();

        // Act
        var byName = await instanceRepository.SearchInstances(UseCase, [storey, space], "SPACE", take: 10);
        var byId = await instanceRepository.SearchInstances(UseCase, [storey, space], storeys[1], take: 10);
        var limited = await instanceRepository.SearchInstances(UseCase, [storey, space], "space", take: 2);
        var leftOut = await instanceRepository.SearchInstances(UseCase, [storey], "space", take: 10);

        // Assert
        byName.Select(i => i.Name).ShouldBe(["Space 1", "Space 2", "Space 3"]);
        byName[0].ClassificationId.ShouldBe(space);
        byId.ShouldHaveSingleItem().Id.ShouldBe(storeys[1]);
        limited.Count.ShouldBe(2);
        leftOut.ShouldBeEmpty();
    }

    [Fact]
    public async Task When_AnotherUseCaseHoldsSomeInstancesAndRelations_Then_TheyAreLeftOutOfItsCountsNeighbourhoodAndSearch()
    {
        // Arrange: another use case holds a fourth space only it has, and the building and the
        // second storey with the relation between them, which this one holds as well.
        var other = TestUseCases.Other;
        var (riverside, storeys, spaces) = await BuildingWithStoreysAndSpaces();
        var theirs = Guid.NewGuid().ToString();
        instanceRepository.StageNode(null, theirs, space, other, "Space 4", new Dictionary<string, string?>());
        instanceRepository.StageMembership(other, storeys[1], holds: true);
        instanceRepository.StageMembership(other, riverside, holds: true);
        instanceRepository.StageRelation(other, storeys[1], theirs, "hasSpace");
        instanceRepository.StageRelation(other, riverside, storeys[1], "hasStorey");
        await instanceRepository.FlushStaged();

        // Act
        var instances = await instanceRepository.CountInstances(UseCase, [building, storey, space]);
        var links = await instanceRepository.CountRelations(UseCase, [building, storey, space]);
        var theirLinks = await instanceRepository.CountRelations(other, [building, storey, space]);
        var neighbourhood = await instanceRepository.GetNeighbourhood(UseCase, storeys[1], [building, storey, space], limit: 10);
        var found = await instanceRepository.SearchInstances(UseCase, [space], "space", take: 10);
        var notHeld = await instanceRepository.GetNeighbourhood(UseCase, theirs, [building, storey, space], limit: 10);

        // Assert
        instances.ShouldBe(new Dictionary<string, int> { [building] = 1, [storey] = 2, [space] = 3 }, ignoreOrder: true);
        links.ShouldBe([new ClassLink(building, "hasStorey", storey, 2), new ClassLink(storey, "hasSpace", space, 3)], ignoreOrder: true);
        theirLinks.ShouldBe([new ClassLink(building, "hasStorey", storey, 1), new ClassLink(storey, "hasSpace", space, 1)], ignoreOrder: true);
        neighbourhood!.Neighbours.Select(n => n.Id).ShouldBe([riverside, spaces[2]], ignoreOrder: true);
        found.Select(i => i.Name).ShouldBe(["Space 1", "Space 2", "Space 3"]);
        notHeld.ShouldBeNull();
    }

    /// <summary>A building with two storeys, the first with two spaces and the second with one, and a hidden node.</summary>
    private async Task<(string Building, string[] Storeys, string[] Spaces)> BuildingWithStoreysAndSpaces()
    {
        var riverside = Stage(building, "RIVERSIDE");
        var storeys = new[] { Stage(storey, "EG"), Stage(storey, "OG") };
        var spaces = new[] { Stage(space, "Space 1"), Stage(space, "Space 2"), Stage(space, "Space 3") };
        Stage(hidden, "Hidden space");

        instanceRepository.StageRelation(UseCase, riverside, storeys[0], "hasStorey");
        instanceRepository.StageRelation(UseCase, riverside, storeys[1], "hasStorey");
        instanceRepository.StageRelation(UseCase, storeys[0], spaces[0], "hasSpace");
        instanceRepository.StageRelation(UseCase, storeys[0], spaces[1], "hasSpace");
        instanceRepository.StageRelation(UseCase, storeys[1], spaces[2], "hasSpace");
        await instanceRepository.FlushStaged();

        return (riverside, storeys, spaces);
    }

    private string Stage(string classificationId, string name)
    {
        var id = Guid.NewGuid().ToString();
        instanceRepository.StageNode(null, id, classificationId, UseCase, name, new Dictionary<string, string?>());
        return id;
    }
}
