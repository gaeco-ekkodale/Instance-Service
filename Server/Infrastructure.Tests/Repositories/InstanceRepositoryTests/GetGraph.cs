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
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Graph;

namespace Gaeco.Instance.Infrastructure.Tests.Repositories.InstanceRepositoryTests;

/// <summary>
/// The graph of some classifications, and the part of it made of some instances: the instances a
/// use case holds with every relation that touches them among those it holds, each relation once.
/// </summary>
[Collection(nameof(DatabaseTestCollection))]
[Trait("Category", "Integration")]
public class GetGraph
{
    private static readonly Guid UseCase = Guid.Parse("8d5c0000-0000-0000-0000-000000000001");

    private readonly GremlinInstanceRepository instanceRepository;

    public GetGraph(ArcadeDbDatabaseFixture graphFixture, DbContextFixture dbContextFixture)
    {
        // Each access to the traversal source empties the graph.
        instanceRepository = new GremlinInstanceRepository(graphFixture.TraversalSource, dbContextFixture.DbContext, ArcadeDbDatabaseFixture.Http);
    }

    [Fact]
    public async Task When_EveryInstanceIsSelected_Then_EachComesOnce_WithEachRelationOnce()
    {
        // Arrange
        var building = await instanceRepository.CreateInstance(UseCase, "RIVERSIDE", "Building", []);
        var address = await instanceRepository.CreateInstance(UseCase, "Street 1", "Address", []);
        var loner = await instanceRepository.CreateInstance(UseCase, "loner", "Address", []);
        await instanceRepository.CreateRelations(
            new InstanceRelation { SubjectId = building, ObjectId = address, PredicateUri = "hasAddress" },
            new InstanceRelation { SubjectId = address, ObjectId = building, PredicateUri = "isAddressOf" });

        // Act
        var graph = await instanceRepository.GetGraph(UseCase, ["Building", "Address"]);

        // Assert
        graph.Instances.Select(i => (i.Id, i.Name, i.ClassificationId)).ShouldBe(
            [(building, "RIVERSIDE", "Building"), (address, "Street 1", "Address"), (loner, "loner", "Address")], ignoreOrder: true);
        Triples(graph).ShouldBe([(building, "hasAddress", address), (address, "isAddressOf", building)], ignoreOrder: true);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public async Task When_InstancesAreOutsideTheSelection_Then_TheRelationsBetweenThemAndTheSelectionComeAlong(int others)
    {
        // Arrange: once with fewer instances outside the selection than inside, once with more.
        var building = await instanceRepository.CreateInstance(UseCase, "building", "Building", []);
        var address = await instanceRepository.CreateInstance(UseCase, "address", "Address", []);
        var site = await instanceRepository.CreateInstance(UseCase, "site", "Site", []);
        for (var i = 1; i < others; i++)
            await instanceRepository.CreateInstance(UseCase, $"other {i}", "Site", []);
        await instanceRepository.CreateRelations(
            new InstanceRelation { SubjectId = building, ObjectId = address, PredicateUri = "hasAddress" },
            new InstanceRelation { SubjectId = site, ObjectId = building, PredicateUri = "hasBuilding" },
            new InstanceRelation { SubjectId = address, ObjectId = site, PredicateUri = "nearby" });

        // Act
        var graph = await instanceRepository.GetGraph(UseCase, ["Building", "Address"]);

        // Assert
        graph.Instances.Select(i => i.Id).ShouldBe([building, address], ignoreOrder: true);
        Triples(graph).ShouldBe(
            [(building, "hasAddress", address), (site, "hasBuilding", building), (address, "nearby", site)], ignoreOrder: true);
    }

    [Fact]
    public async Task When_TheClassificationsTakeSeveralLookups_Then_EveryInstanceComes_WithEachRelationOnce()
    {
        // Arrange: a chain with a classification per instance, so that relations cross lookups, and
        // the last ten outside the selection.
        var chain = new List<string>();
        for (var i = 0; i < 120; i++)
            chain.Add(await instanceRepository.CreateInstance(UseCase, $"storey {i}", $"Storey {i}", []));
        await instanceRepository.CreateRelations([.. chain.Zip(chain.Skip(1),
            (below, above) => new InstanceRelation { SubjectId = above, ObjectId = below, PredicateUri = "above" })]);

        // Act
        var graph = await instanceRepository.GetGraph(UseCase, [.. Enumerable.Range(0, 110).Select(i => $"Storey {i}")]);

        // Assert: the relation from the first one outside comes along, those among the others not.
        graph.Instances.Select(i => i.Id).ShouldBe(chain.Take(110), ignoreOrder: true);
        Triples(graph).ShouldBe(
            chain.Take(111).Zip(chain.Skip(1).Take(110), (below, above) => (above, "above", below)), ignoreOrder: true);
    }

    [Fact]
    public async Task When_AClassificationTakesSeveralPages_Then_EveryActiveInstanceComesOnce_WithEachRelationOnce()
    {
        // Arrange: more instances of one classification than two pages hold, every tenth archived,
        // each active one related to the next active one, and one relation from outside.
        var space = $"Space {Guid.NewGuid()}";
        var ids = Enumerable.Range(0, 11_000).Select(_ => Guid.NewGuid().ToString()).ToList();
        var active = ids.Where((_, i) => i % 10 != 9).ToList();
        for (var i = 0; i < ids.Count; i++)
        {
            instanceRepository.StageNode(null, ids[i], space, UseCase, $"space {i}", new Dictionary<string, string?>(),
                status: i % 10 == 9 ? InstanceStatus.Archived : InstanceStatus.Active);
        }

        var site = Guid.NewGuid().ToString();
        instanceRepository.StageNode(null, site, $"Site {Guid.NewGuid()}", UseCase, "site", new Dictionary<string, string?>());
        foreach (var (from, to) in active.Zip(active.Skip(1)))
            instanceRepository.StageRelation(UseCase, from, to, "next");
        instanceRepository.StageRelation(UseCase, site, active[0], "contains");
        await instanceRepository.FlushStaged(TestContext.Current.CancellationToken);

        // Act
        var graph = await instanceRepository.GetGraph(UseCase, [space], TestContext.Current.CancellationToken);

        // Assert
        graph.Instances.Select(i => i.Id).ShouldBe(active, ignoreOrder: true);
        graph.Relations.Count.ShouldBe(active.Count);
        Triples(graph).Distinct().Count().ShouldBe(active.Count);
        Triples(graph).ShouldContain((site, "contains", active[0]));
    }

    [Fact]
    public async Task When_NoClassificationIsSelected_Then_NothingIsRead()
    {
        // Arrange
        await instanceRepository.CreateInstance(UseCase, "building", "Building", []);

        // Act
        var graph = await instanceRepository.GetGraph(UseCase, []);

        // Assert
        graph.Instances.ShouldBeEmpty();
        graph.Relations.ShouldBeEmpty();
    }

    [Fact]
    public async Task When_APartIsRead_Then_TheGivenInstancesComeWithEveryRelationTouchingThem_EachOnce()
    {
        // Arrange
        var building = await instanceRepository.CreateInstance(UseCase, "building", "Building", []);
        var address = await instanceRepository.CreateInstance(UseCase, "address", "Address", []);
        var other = await instanceRepository.CreateInstance(UseCase, "other", "Building", []);
        var site = await instanceRepository.CreateInstance(UseCase, "site", "Site", []);
        await instanceRepository.CreateRelations(
            new InstanceRelation { SubjectId = building, ObjectId = address, PredicateUri = "hasAddress" },
            new InstanceRelation { SubjectId = other, ObjectId = building, PredicateUri = "nextTo" },
            new InstanceRelation { SubjectId = site, ObjectId = address, PredicateUri = "hasAddress" },
            new InstanceRelation { SubjectId = other, ObjectId = site, PredicateUri = "onSite" });

        // Act
        var part = await instanceRepository.GetGraphPart(UseCase, [building, address, building], ["Building", "Address"]);

        // Assert: the relation between the two is read at both ends and comes once; the one between
        // other and site touches neither.
        part.Instances.Select(i => (i.Id, i.Name, i.ClassificationId))
            .ShouldBe([(building, "building", "Building"), (address, "address", "Address")], ignoreOrder: true);
        Triples(part).ShouldBe(
            [(building, "hasAddress", address), (other, "nextTo", building), (site, "hasAddress", address)], ignoreOrder: true);
    }

    [Fact]
    public async Task When_APartIsLargerThanOneLookup_Then_EveryInstanceComes_WithEachRelationOnce()
    {
        // Arrange: a chain, so that the relations between two lookups are read at both ends.
        var chain = new List<string>();
        for (var i = 0; i < 120; i++)
            chain.Add(await instanceRepository.CreateInstance(UseCase, $"storey {i}", "Storey", []));
        await instanceRepository.CreateRelations([.. chain.Zip(chain.Skip(1),
            (below, above) => new InstanceRelation { SubjectId = above, ObjectId = below, PredicateUri = "above" })]);

        // Act
        var part = await instanceRepository.GetGraphPart(UseCase, chain, ["Storey"]);

        // Assert
        part.Instances.Select(i => i.Id).ShouldBe(chain, ignoreOrder: true);
        part.Relations.Count.ShouldBe(chain.Count - 1);
        part.Relations.Distinct().Count().ShouldBe(chain.Count - 1);
    }

    [Fact]
    public async Task When_APartNamesUnknownInstancesOrOnesOfOtherClassifications_Then_TheyAreLeftOut()
    {
        // Arrange
        var building = await instanceRepository.CreateInstance(UseCase, "building", "Building", []);
        var site = await instanceRepository.CreateInstance(UseCase, "site", "Site", []);
        await instanceRepository.CreateRelations(
            new InstanceRelation { SubjectId = site, ObjectId = building, PredicateUri = "hasBuilding" });

        // Act
        var part = await instanceRepository.GetGraphPart(UseCase, [site, Guid.NewGuid().ToString()], ["Building"]);

        // Assert
        part.Instances.ShouldBeEmpty();
        part.Relations.ShouldBeEmpty();
    }

    [Fact]
    public async Task When_AnotherUseCaseHoldsSomeInstances_Then_TheyAndTheRelationsToThemAreLeftOut()
    {
        // Arrange: the same classifications in two use cases, one instance in both.
        var other = Guid.Parse("8d5c0000-0000-0000-0000-000000000002");
        var shared = Guid.NewGuid().ToString();
        var mine = Guid.NewGuid().ToString();
        var theirs = Guid.NewGuid().ToString();
        instanceRepository.StageNode(null, shared, "Building", UseCase, "shared", new Dictionary<string, string?>());
        instanceRepository.StageMembership(other, shared, holds: true);
        instanceRepository.StageNode(null, mine, "Address", UseCase, "mine", new Dictionary<string, string?>());
        instanceRepository.StageNode(null, theirs, "Address", other, "theirs", new Dictionary<string, string?>());
        instanceRepository.StageRelation(UseCase, shared, mine, "hasAddress");
        instanceRepository.StageRelation(other, shared, theirs, "hasAddress");
        await instanceRepository.FlushStaged(TestContext.Current.CancellationToken);

        // Act
        var graph = await instanceRepository.GetGraph(UseCase, ["Building", "Address"], TestContext.Current.CancellationToken);
        var theirGraph = await instanceRepository.GetGraph(other, ["Building", "Address"], TestContext.Current.CancellationToken);
        var part = await instanceRepository.GetGraphPart(UseCase, [shared, theirs], ["Building", "Address"], TestContext.Current.CancellationToken);

        // Assert
        graph.Instances.Select(i => i.Id).ShouldBe([shared, mine], ignoreOrder: true);
        Triples(graph).ShouldBe([(shared, "hasAddress", mine)]);
        theirGraph.Instances.Select(i => i.Id).ShouldBe([shared, theirs], ignoreOrder: true);
        Triples(theirGraph).ShouldBe([(shared, "hasAddress", theirs)]);
        part.Instances.ShouldHaveSingleItem().Id.ShouldBe(shared);
        Triples(part).ShouldBe([(shared, "hasAddress", mine)]);
    }

    private static IEnumerable<(string, string, string)> Triples(GraphPart part) =>
        part.Relations.Select(r => (r.SubjectId, r.PredicateUri, r.ObjectId));
}
