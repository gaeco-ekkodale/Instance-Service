// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Api.Dto;
using Gaeco.Instance.Api.Services;
using Gaeco.Instance.Api.Tests.TestData;
using Gaeco.Instance.Api.Utilities.Provider;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Enums;
using Gaeco.Instance.Domain.Models.Navigation;
using Gaeco.Instance.Domain.Repositories;
using Gaeco.Instance.Infrastructure.Exceptions;
using NSubstitute;
using Shouldly;

namespace Gaeco.Instance.Api.Tests.Services;

/// <summary>
/// The navigation view lists only what the caller may read in the use case: classifications,
/// values and the counts of the relation tabs.
/// </summary>
public class NavigationServiceTests
{
    private static readonly Guid UseCase = Guid.Parse("0e5ac0de-0000-4000-8000-000000000001");
    private static readonly Guid Group = Guid.Parse("0e5ac0de-0000-4000-8000-0000000000aa");
    private const string Room = "urn:room";
    private const string Door = "urn:door";
    private const string Secret = "urn:secret";
    private const string Area = "urn:area";
    private const string Code = "urn:code";

    private readonly INavigationRepository _navigation = Substitute.For<INavigationRepository>();
    private readonly IInstanceRepository _instances = Substitute.For<IInstanceRepository>();
    private readonly IAccessRightsProvider _rights = Substitute.For<IAccessRightsProvider>();
    private readonly IUserGroupProvider _groups = Substitute.For<IUserGroupProvider>();
    private readonly IOntologyProvider _ontology = Substitute.For<IOntologyProvider>();
    private readonly IGuidelineReconstructionService _reconstruction = Substitute.For<IGuidelineReconstructionService>();
    private readonly NavigationService _service;

    public NavigationServiceTests()
    {
        _groups.GetUserGroupIdsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns([Group.ToString()]);
        _rights.ReturnsRights(
        [
            Right(Room, Area, PropertyRight.Write),
            Right(Room, Code, PropertyRight.None),
            Right(Door, Code, PropertyRight.Read),
        ]);
        _ontology.GetRelationLabelsAsync(Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, string> { ["urn:contains"] = "contains" });
        _navigation.QueryAsync(Arg.Any<InstanceQuery>(), Arg.Any<CancellationToken>()).Returns(new InstancePage());
        Holds("room-1", Room);

        _reconstruction.GetClassificationSummariesAsync(Arg.Any<CancellationToken>())
            .Returns([new ClassificationSummary(Room, "Room", "IBPDI")]);

        _service = new NavigationService(_navigation, _instances, _rights, _groups, _ontology, _reconstruction);
    }

    [Fact]
    public async Task A_list_names_only_readable_classifications_and_properties()
    {
        await _service.BrowseAsync(UseCase, new BrowseQuery { ClassificationIds = [Room, Secret] }, "token", TestContext.Current.CancellationToken);

        await _navigation.Received(1).QueryAsync(
            Arg.Is<InstanceQuery>(q => q.ClassificationIds.SequenceEqual(new[] { Room })
                && q.ReadableProperties[Room].SequenceEqual(new[] { Area })
                && q.UseCaseId == UseCase),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Values_the_caller_may_not_read_are_left_out_of_the_items()
    {
        _navigation.QueryAsync(Arg.Any<InstanceQuery>(), Arg.Any<CancellationToken>()).Returns(new InstancePage
        {
            Total = 1,
            Items = [new InstanceMetaData { Id = "room-1", Name = "R1", ClassificationId = Room, Version = 3, Properties = new() { [Area] = "12", [Code] = "x" } }],
        });

        var result = await _service.BrowseAsync(UseCase, new BrowseQuery { ClassificationIds = [Room] }, "token", TestContext.Current.CancellationToken);

        result.Items.Single().Properties.Keys.ShouldBe([Area]);
        result.Items.Single().Version.ShouldBe(3);
    }

    [Fact]
    public async Task Neighbours_need_a_relation()
    {
        await Should.ThrowAsync<ArgumentException>(() =>
            _service.BrowseAsync(UseCase, new BrowseQuery { InstanceId = "room-1" }, "token", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Neighbours_of_an_element_the_use_case_does_not_hold_are_not_found()
    {
        var query = new BrowseQuery { InstanceId = "elsewhere", Relations = [new BrowseRelation { PredicateUri = "urn:contains" }] };

        await Should.ThrowAsync<NotFoundException>(() => _service.BrowseAsync(UseCase, query, "token", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Neighbours_of_an_element_the_caller_may_not_read_are_refused()
    {
        Holds("secret-1", Secret);
        var query = new BrowseQuery { InstanceId = "secret-1", Relations = [new BrowseRelation { PredicateUri = "urn:contains" }] };

        await Should.ThrowAsync<UnauthorizedAccessException>(() => _service.BrowseAsync(UseCase, query, "token", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Relation_counts_leave_out_unreadable_classifications_and_carry_the_label()
    {
        _navigation.CountRelationsAsync(UseCase, "room-1", Arg.Any<CancellationToken>()).Returns(
        [
            new RelationCount { PredicateUri = "urn:contains", Direction = RelationDirection.Outgoing, ClassificationId = Door, Count = 2 },
            new RelationCount { PredicateUri = "urn:contains", Direction = RelationDirection.Outgoing, ClassificationId = Secret, Count = 5 },
        ]);

        var counts = await _service.CountRelationsAsync(UseCase, "room-1", "token", TestContext.Current.CancellationToken);

        counts.Single().ClassificationId.ShouldBe(Door);
        counts.Single().Label.ShouldBe("contains");
    }

    [Fact]
    public async Task Every_readable_classification_is_counted_also_without_elements()
    {
        _instances.CountInstances(UseCase, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, int> { [Room] = 4 });

        var counts = await _service.CountClassificationsAsync(UseCase, "token", TestContext.Current.CancellationToken);

        counts.Select(c => (c.ClassificationId, c.Name, c.GuidelineName, c.Count)).ShouldBe([(Door, Door, "", 0), (Room, "Room", "IBPDI", 4)]);
    }

    private void Holds(string id, string classificationId)
    {
        _instances.HeldBy(UseCase, Arg.Is<IReadOnlyCollection<string>>(ids => ids.Contains(id)), Arg.Any<CancellationToken>())
            .Returns(new HashSet<string> { id });
        _instances.GetMetadataWithoutValues(Arg.Is<IReadOnlyCollection<string>>(ids => ids.Contains(id)), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, InstanceMetaData> { [id] = new() { Id = id, ClassificationId = classificationId } });
    }

    private static AccessRight Right(string classification, string property, PropertyRight right) => new()
    {
        UseCaseId = UseCase,
        UserGroupId = Group,
        ClassificationIdentifier = classification,
        PropertyIdentifier = property,
        Right = right,
    };
}
