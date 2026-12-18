// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Api.Services;
using Gaeco.Instance.Api.Tests.TestData;
using Gaeco.Instance.Api.Utilities;
using Gaeco.Instance.Api.Utilities.Provider;
using Gaeco.Instance.Domain.Repositories;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Enums;
using Gaeco.Instance.Domain.Models.Graph;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace Gaeco.Instance.Api.Tests.Services;

using Instance = Gaeco.Instance.Domain.Models.Instance;

/// <summary>
/// The graph of a use case: which instances it holds with which accessibility, and for the filtered
/// graph which instances carry their stored property values, depending on the caller's right to
/// read the metadata of their classification.
/// </summary>
public sealed class GraphServiceTests
{
    private static readonly Guid UseCaseId = Guid.Parse("3fa85f64-5717-4562-b3fc-2c963f66afa6");
    private const string UserGroupId = "11111111-1111-1111-1111-111111111111";
    private const string OtherUserGroupId = "22222222-2222-2222-2222-222222222222";
    private const string Token = "token";
    private const string Building = "https://ibpdi.datacat.org/class/Building";
    private const string Address = "https://ibpdi.datacat.org/class/Address";
    private const string HasAddress = "https://ibpdi.org/ontology/2.0/hasAddress";
    private const string Query = "MATCH (a)<-[r]-(b)\nWHERE r.Label CONTAINS 'hasAddress'\nRETURN a, b";

    private readonly IInstanceRepository _repository = Substitute.For<IInstanceRepository>();
    private readonly IAccessRightsProvider _accessRightsProvider = Substitute.For<IAccessRightsProvider>();
    private readonly IUserGroupProvider _userGroupProvider = Substitute.For<IUserGroupProvider>();
    private readonly IOntologyProvider _ontologyProvider = Substitute.For<IOntologyProvider>();

    private readonly GraphService _service;

    public GraphServiceTests()
    {
        _service = new GraphService(NullLogger<GraphService>.Instance, _repository, _accessRightsProvider,
            _userGroupProvider, new CypherToLinqTranslator(), _ontologyProvider);

        // The caller's group may read Building; Address is readable for another group only.
        _accessRightsProvider.ReturnsRights([Right(Building), Right(Address, userGroupId: OtherUserGroupId)]);
        _userGroupProvider.GetUserGroupIdsAsync(Token, Arg.Any<CancellationToken>()).Returns([UserGroupId]);
        _ontologyProvider.GetRelationLabelsAsync(Arg.Any<CancellationToken>()).Returns(new Dictionary<string, string>());
    }

    [Fact]
    public async Task FilteredGraph_ReadingValues_LoadsThoseOfTheReadableCandidates_Only()
    {
        _repository.ReturnsGraph(
        [
            Node("b1", Building, Relation("b1", "a1")),
            Node("b2", Building, Relation("b2", "a1")),
            Node("a1", Address)
        ], values: new Dictionary<string, Dictionary<string, string>>
        {
            ["b1"] = new() { ["height"] = "12" },
            ["b2"] = new() { ["height"] = "3" },
            ["a1"] = new() { ["secret"] = "s" },
        });
        _repository.GetMetadata(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>()).Returns(call =>
            (IReadOnlyDictionary<string, InstanceMetaData>)new[]
            {
                new InstanceMetaData { Id = "b1", ClassificationId = Building, Properties = new() { ["height"] = "12" } },
                new InstanceMetaData { Id = "b2", ClassificationId = Building, Properties = new() { ["height"] = "3" } },
                new InstanceMetaData { Id = "a1", ClassificationId = Address, Properties = new() { ["secret"] = "s" } }
            }
            .Where(metadata => call.ArgAt<IReadOnlyCollection<string>>(0).Contains(metadata.Id))
            .ToDictionary(metadata => metadata.Id));

        var result = await _service.GetFilteredGraphAsync(UseCaseId, ValuesQuery("b.Properties.height = '12'"), Token);

        var properties = result.Instances.ToDictionary(t => t.instance.Id, t => t.instance.Properties);
        properties.Keys.ShouldBe(["b1", "a1"], ignoreOrder: true);
        properties["b1"].ShouldBe(new Dictionary<string, string> { ["height"] = "12" });
        properties["a1"].ShouldBeEmpty();
        // b2 fails the condition in the database; a1 the caller may not read.
        await _repository.Received(1).GetMetadata(
            Arg.Is<IReadOnlyCollection<string>>(ids => ids.SequenceEqual(new[] { "b1" })), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FilteredGraph_NotReadingValues_LoadsNone_AndDoesNotAskForTheUserGroups()
    {
        _repository.ReturnsGraph([Node("b1", Building, Relation("b1", "a1")), Node("a1", Address)]);

        var result = await _service.GetFilteredGraphAsync(UseCaseId, Query, Token);

        result.Instances.Select(t => t.instance.Id).ShouldBe(["b1", "a1"], ignoreOrder: true);
        await _repository.DidNotReceiveWithAnyArgs().GetMetadata(default(IReadOnlyCollection<string>)!, default);
        await _userGroupProvider.DidNotReceiveWithAnyArgs().GetUserGroupIdsAsync(default!, default);
    }

    [Fact]
    public async Task FilteredGraph_NarrowedByThePredicate_ReadsTheCandidates_NotTheWholeGraph()
    {
        // Another predicate, which the query leaves out.
        _repository.ReturnsGraph(
        [
            Node("b1", Building, Relation("b1", "a1")),
            Node("b2", Building, new InstanceRelation { SubjectId = "b2", PredicateUri = "https://example.org/other", ObjectId = "b1" }),
            Node("a1", Address)
        ]);

        await _service.GetFilteredGraphAsync(UseCaseId, Query, Token);

        await _repository.Received(1).GetRelationCandidates(
            UseCaseId, Arg.Any<IReadOnlyCollection<string>>(),
            Arg.Is<RelationCandidateQuery>(query => query.Predicates!.SequenceEqual(new[] { HasAddress }) && query.Subject == null && query.Object == null),
            Arg.Any<CancellationToken>());
        await _repository.DidNotReceiveWithAnyArgs().GetInstances(default, default(IReadOnlyCollection<string>)!, default, default);
    }

    [Fact]
    public async Task FilteredGraph_ResolvesTheUserGroupsOnce_AndTheRightsOnce()
    {
        _repository.ReturnsGraph(
        [
            Node("b1", Building, Relation("b1", "a1")),
            Node("b2", Building, Relation("b2", "a2")),
            Node("b3", Building, Relation("b3", "a1")),
            Node("a1", Address),
            Node("a2", Address)
        ]);

        await _service.GetFilteredGraphAsync(UseCaseId, ValuesQuery("b.Name CONTAINS 'b' OR b.Properties.height = '1'"), Token);

        await _userGroupProvider.Received(1).GetUserGroupIdsAsync(Token, Arg.Any<CancellationToken>());
        await _accessRightsProvider.Received(1).GetAccessibilitiesAsync(UseCaseId, Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FilteredGraph_WithoutRelevantInstances_DoesNotAskForTheUserGroups()
    {
        _repository.ReturnsGraph([Node("other", "https://example.org/class/Other")]);

        await _service.GetFilteredGraphAsync(UseCaseId, Query, Token);

        await _userGroupProvider.DidNotReceiveWithAnyArgs().GetUserGroupIdsAsync(default!, default);
    }

    [Fact]
    public async Task Graph_GivesEachInstanceTheAccessibilityOfItsClassification_AndLeavesOutClassificationsWithoutRights()
    {
        const string Site = "https://ibpdi.datacat.org/class/Site";
        _accessRightsProvider.ReturnsRights(
        [
            Right(Building, PropertyRight.Write), Right(Building, PropertyRight.Write),
            Right(Address, PropertyRight.Read), Right(Address, PropertyRight.Write),
            Right(Site, PropertyRight.Read),
            Right("https://ibpdi.datacat.org/class/Land", PropertyRight.Write, useCaseId: Guid.NewGuid())
        ]);
        _repository.ReturnsGraph(
        [
            Node("b1", Building, Relation("b1", "a1")),
            Node("a1", Address),
            Node("s1", Site),
            Node("l1", "https://ibpdi.datacat.org/class/Land", Relation("l1", "x1"))
        ]);

        var result = await _service.GetGraphAsync(UseCaseId);

        result.Instances.ToDictionary(t => t.instance.Id, t => t.accessibility).ShouldBe(new Dictionary<string, Accessibility>
        {
            ["b1"] = Accessibility.FullControl,
            ["a1"] = Accessibility.ReadWrite,
            ["s1"] = Accessibility.ReadOnly
        });
        result.Relations.Select(r => r.SubjectId).ShouldBe(["b1"]);
    }

    [Fact]
    public async Task GraphPart_HasTheReadableOfTheGivenInstances_WithTheirAccessibility_AndLabelledRelations()
    {
        const string Secret = "https://example.org/class/Secret";
        _repository.ReturnsGraph(
        [
            Node("b1", Building, Relation("b1", "a1")),
            Node("a1", Address),
            Node("x1", Secret, Relation("x1", "b1")),
        ]);
        _ontologyProvider.GetRelationLabelsAsync(Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, string> { [HasAddress] = "has Address" });

        var part = await _service.GetGraphPartAsync(UseCaseId, ["b1", "x1", "unknown"]);

        part.Instances.Select(t => (t.instance.Id, t.accessibility)).ShouldBe([("b1", Accessibility.ReadOnly)]);
        // Every relation touching it, also the one from an instance the use case has no right on - as in the whole graph.
        part.Relations.Select(r => (r.SubjectId, r.ObjectId, r.Label)).ShouldBe(
            [("b1", "a1", "has Address"), ("x1", "b1", "has Address")], ignoreOrder: true);
    }

    // ── Parts of a large graph ───────────────────────────────────────────────

    [Fact]
    public async Task Overview_CountsTheClassificationsWithARight_AndLabelsTheRelationsBetweenThem()
    {
        _repository.CountInstances(Arg.Any<Guid?>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, int> { [Address] = 1, [Building] = 2 });
        _repository.CountRelations(Arg.Any<Guid>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns([new ClassLink(Building, HasAddress, Address, 2)]);
        _ontologyProvider.GetRelationLabelsAsync(Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, string> { [HasAddress] = "has Address" });

        var overview = await _service.GetOverviewAsync(UseCaseId);

        overview.Classes.ShouldBe(
        [
            new GraphOverviewClass(Building, Accessibility.ReadOnly, 2),
            new GraphOverviewClass(Address, Accessibility.ReadOnly, 1),
        ]);
        overview.Links.ShouldBe([new GraphOverviewLink(Building, HasAddress, "has Address", Address, 2)]);
        await _repository.Received(1).CountInstances(
            Arg.Any<Guid?>(), Arg.Is<IReadOnlyCollection<string>>(ids => ids.Order().SequenceEqual(new[] { Address, Building }.Order())),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ClassesGraph_LeavesOutClassificationsWithoutARight()
    {
        _repository.ReturnsGraph(
        [
            Node("b1", Building, Relation("b1", "a1")),
            Node("a1", Address),
            Node("o1", "https://example.org/class/Other"),
        ]);

        var graph = await _service.GetClassesGraphAsync(UseCaseId, [Building, "https://example.org/class/Other"]);

        graph.Instances.Select(t => t.instance.Id).ShouldBe(["b1"]);
        graph.Relations.ShouldHaveSingleItem().ObjectId.ShouldBe("a1");
    }

    [Fact]
    public async Task Neighbourhood_OfAnInstanceOutsideTheUseCase_IsNothing()
    {
        _repository.GetNeighbourhood(UseCaseId, "x", Arg.Any<IReadOnlyCollection<string>>(), 10, Arg.Any<CancellationToken>())
            .Returns((Neighbourhood?)null);

        (await _service.GetNeighbourhoodAsync(UseCaseId, "x", 10)).ShouldBeNull();
    }

    [Fact]
    public async Task Neighbourhood_HasTheInstanceFirst_EachWithItsAccessibility_AndTheCountOfAllNeighbours()
    {
        var relation = Relation("b1", "a1");
        _repository.GetNeighbourhood(UseCaseId, "b1", Arg.Any<IReadOnlyCollection<string>>(), 1, Arg.Any<CancellationToken>())
            .Returns(new Neighbourhood(Node("b1", Building), [Node("a1", Address)], [relation], NeighbourCount: 5));
        _ontologyProvider.GetRelationLabelsAsync(Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, string> { [HasAddress] = "has Address" });

        var neighbourhood = await _service.GetNeighbourhoodAsync(UseCaseId, "b1", 1);

        neighbourhood!.Instances.Select(t => (t.instance.Id, t.accessibility))
            .ShouldBe([("b1", Accessibility.ReadOnly), ("a1", Accessibility.ReadOnly)]);
        neighbourhood.Relations.ShouldHaveSingleItem().Label.ShouldBe("has Address");
        neighbourhood.NeighbourCount.ShouldBe(5);
    }

    [Fact]
    public async Task Search_LooksOnlyAmongTheClassificationsWithARight()
    {
        _repository.SearchInstances(Arg.Any<Guid>(), Arg.Any<IReadOnlyCollection<string>>(), "riverside", 20, Arg.Any<CancellationToken>())
            .Returns([Node("b1", Building)]);

        var found = await _service.SearchAsync(UseCaseId, "riverside", 20);

        found.Instances.ShouldHaveSingleItem().accessibility.ShouldBe(Accessibility.ReadOnly);
        await _repository.Received(1).SearchInstances(
            UseCaseId, Arg.Is<IReadOnlyCollection<string>>(ids => ids.Order().SequenceEqual(new[] { Address, Building }.Order())),
            "riverside", 20, Arg.Any<CancellationToken>());
    }

    /// <summary>The relations to addresses whose subject also meets <paramref name="condition"/>.</summary>
    private static string ValuesQuery(string condition) =>
        $"MATCH (a)<-[r]-(b)\nWHERE r.Label CONTAINS 'hasAddress' AND {condition}\nRETURN a, b";

    private static AccessRight Right(
        string classificationId, PropertyRight right = PropertyRight.Read, Guid? useCaseId = null, string userGroupId = UserGroupId) => new()
    {
        UseCaseId = useCaseId ?? UseCaseId,
        UserGroupId = Guid.Parse(userGroupId),
        ClassificationIdentifier = classificationId,
        Right = right
    };

    private static InstanceRelation Relation(string subjectId, string objectId) =>
        new() { SubjectId = subjectId, ObjectId = objectId, PredicateUri = HasAddress };

    private static Instance Node(string id, string classificationId, InstanceRelation? relation = null, Dictionary<string, string>? properties = null) => new()
    {
        Id = id,
        Name = id,
        ClassificationId = classificationId,
        Properties = properties ?? [],
        Relations = relation is null ? [] : [relation]
    };
}
