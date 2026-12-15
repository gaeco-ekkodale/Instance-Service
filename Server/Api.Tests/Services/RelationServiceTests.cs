// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Graph.Contracts;
using Shouldly;
using Gaeco.Instance.Api.Tests.TestData;
using Gaeco.Instance.Api.Services;
using Gaeco.Instance.Api.Utilities;
using Gaeco.Instance.Api.Utilities.Provider;
using Gaeco.Instance.Infrastructure.Exceptions;
using Gaeco.Instance.Domain.Repositories;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Api.Dto;
using InstanceRelation = Gaeco.Instance.Domain.Models.InstanceRelation;
using Gaeco.Instance.Domain.Models.Graph;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using static Gaeco.Instance.Api.Tests.TestData.RecordingOutbox;

namespace Gaeco.Instance.Api.Tests.Services;

using Instance = Gaeco.Instance.Domain.Models.Instance;

/// <summary>
/// Relations added and removed from the UI become <c>relation.asserted</c> and
/// <c>relation.withdrawn</c>, based on the version of their subject. Removing works from the
/// relations the instance comes with, and never loads the whole graph to find them.
/// </summary>
public class RelationServiceTests
{
    private static readonly Guid UseCaseId = Guid.Parse("0e5ac0de-0000-4000-8000-000000000001");
    private const string InstanceId = "a";

    private readonly IInstanceRepository _repository = Substitute.For<IInstanceRepository>();
    private readonly IAccessRightsProvider _accessRightsProvider = Substitute.For<IAccessRightsProvider>();
    private readonly IUserGroupProvider _userGroupProvider = Substitute.For<IUserGroupProvider>();
    private readonly IAccessRightHelper _accessRightHelper = Substitute.For<IAccessRightHelper>();
    private readonly IInstanceMetadataService _metadata = Substitute.For<IInstanceMetadataService>();
    private readonly GraphChangeWriter _writer;
    private readonly RecordingOutbox _outbox;

    public RelationServiceTests()
    {
        _accessRightsProvider.ReturnsRights([]);
        _userGroupProvider.GetUserGroupIdsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns([]);

        // The use case holds every instance.
        _repository.HeldBy(UseCaseId, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlySet<string>>(call.Arg<IReadOnlyCollection<string>>().ToHashSet()));
        AllowDeletingRelations(true);
        AllowCreatingRelations(true);
        _metadata.GetMetadataAsync(UseCaseId, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => Readable(call.ArgAt<string>(1)));
        _metadata.GetMetadataAsync(UseCaseId, Arg.Any<IEnumerable<string>>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => call.ArgAt<IEnumerable<string>>(1).Where(id => id != "missing").Select(Readable).ToList());
        (_writer, _outbox) = Writer();
    }

    private static InstanceMetadataResult Readable(string id) => new() { Metadata = Metadata(id, $"class-{id}", version: 4) };

    [Fact]
    public async Task When_RelationsAreCreated_Then_TheirEndsAreReadTogether()
    {
        // Act
        await Service().CreateAsync(UseCaseId, [new RelationCommand("a", "p1", "b"), new RelationCommand("a", "p2", "c"), new RelationCommand("b", "p3", "c")], Token());

        // Assert: one read for the three ends, none one by one.
        await _metadata.Received(1).GetMetadataAsync(UseCaseId,
            Arg.Is<IEnumerable<string>>(ids => ids.Order().SequenceEqual(new[] { "a", "b", "c" })), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _metadata.DidNotReceive().GetMetadataAsync(UseCaseId, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        _outbox.Saved.Count.ShouldBe(3);
    }

    [Fact]
    public async Task When_RelationsAreCreated_Then_TheOnesTheCallerMayCreateAreUpserted()
    {
        // Arrange: the caller may link a to b, but not a to c.
        _accessRightHelper
            .CanCreateRelations("class-a", "class-c", Arg.Any<List<string>>(), Arg.Any<IEnumerable<AccessRight>>(), UseCaseId)
            .Returns(false);

        // Act
        await Service().CreateAsync(UseCaseId, [new RelationCommand("a", "p1", "b", SubjectVersion: 2), new RelationCommand("a", "p2", "c")], Token());

        // Assert
        var message = _outbox.Saved.ShouldHaveSingleItem();
        EventType(message).ShouldBe(GraphEventTypes.RelationUpserted);
        BasedOn(message).ShouldBe(2);
        Body<RelationUpserted>(message).ShouldSatisfyAllConditions(
            body => body.Status.ShouldBe(NodeStatus.Active),
            body => body.Subject.ShouldBe("a"),
            body => body.Predicate.ShouldBe("p1"),
            body => body.Object.ShouldBe("b"));
    }

    [Fact]
    public async Task When_ARelationIsCreatedWithoutAVersion_Then_ItIsBasedOnTheStoredVersionOfItsSubject()
    {
        // Act
        await Service().CreateAsync(UseCaseId, [new RelationCommand("a", "p1", "b")], Token());

        // Assert
        BasedOn(_outbox.Saved.ShouldHaveSingleItem()).ShouldBe(4);
    }

    [Fact]
    public async Task When_NoRelationMayBeCreated_Then_TheCallerIsRefused()
    {
        // Arrange
        AllowCreatingRelations(false);

        // Act
        var act = () => Service().CreateAsync(UseCaseId, [new RelationCommand("a", "p1", "b")], Token());

        // Assert
        await act.ShouldThrowAsync<UnauthorizedAccessException>();
        _outbox.Saved.ShouldBeEmpty();
    }

    [Fact]
    public async Task When_AnEndOfARelationIsUnknown_Then_NotFoundIsThrown()
    {
        // Arrange
        _metadata.GetMetadataAsync(UseCaseId, "missing", Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new NotFoundException(typeof(InstanceMetaData), "missing"));

        // Act
        var act = () => Service().CreateAsync(UseCaseId, [new RelationCommand("a", "p1", "missing")], Token());

        // Assert
        await act.ShouldThrowAsync<NotFoundException>();
        _outbox.Saved.ShouldBeEmpty();
    }

    [Fact]
    public async Task When_ARelationConnectsAnInstanceToItself_Then_NoneIsCreated()
    {
        // Act
        var act = () => Service().CreateAsync(UseCaseId, [new RelationCommand("a", "p1", "b"), new RelationCommand("a", "self", "a")], Token());

        // Assert
        var exception = await act.ShouldThrowAsync<ArgumentException>();
        exception.Message.ShouldBe(RelationService.SelfRelationMessage("a"));
        _outbox.Saved.ShouldBeEmpty();
    }

    [Fact]
    public async Task When_RelationsAreDeleted_Then_EachRelationOfTheInstanceIsDeletedOnce_BasedOnItsSubject()
    {
        // Arrange: BothE reports the self-loop once per end, and the graph may hand out an edge twice.
        _repository.GetInstance(InstanceId).Returns(InstanceWith(
            Relation("a", "p1", "b"),
            Relation("a", "p1", "b"),
            Relation("b", "p2", "a"),
            Relation("a", "self", "a"),
            Relation("a", "self", "a")));
        _repository.GetMetadata("a").Returns(Metadata("a", "class-a", version: 3));
        _repository.GetMetadata("b").Returns(Metadata("b", "class-b", version: 8));

        // Act
        await Service().DeleteAllAsync(UseCaseId, InstanceId, version: 2, Token());

        // Assert
        _outbox.Saves.ShouldBe(1);
        _outbox.Messages.ShouldHaveSingleItem().BatchId.ShouldNotBeNull();
        _outbox.Saved.Select(message => (Body<RelationUpserted>(message).Status, Body<RelationUpserted>(message).Subject, BasedOn(message), Body<RelationUpserted>(message).Predicate))
            .ShouldBe(
            [
                (NodeStatus.Archived, "a", (long?)2, "p1"),
                (NodeStatus.Archived, "b", (long?)8, "p2"),
                (NodeStatus.Archived, "a", (long?)2, "self"),
            ]);
        await _repository.DidNotReceive().GetInstances(Arg.Any<bool>(), Arg.Any<CancellationToken>());

        // A neighbour linked by several predicates is looked up once.
        await _repository.Received(1).GetMetadata("b");
    }

    [Fact]
    public async Task When_TheOtherEndHasNoMetadata_Then_ItsRelationIsSkipped()
    {
        // Arrange
        _repository.GetInstance(InstanceId).Returns(InstanceWith(
            Relation("a", "p1", "b"),
            Relation("a", "p2", "gone")));
        _repository.GetMetadata("b").Returns(Metadata("b", "class-b"));
        _repository.GetMetadata("gone").Returns((InstanceMetaData?)null);

        // Act
        await Service().DeleteAllAsync(UseCaseId, InstanceId, null, Token());

        // Assert
        Body<RelationUpserted>(_outbox.Saved.ShouldHaveSingleItem()).Object.ShouldBe("b");
    }

    [Fact]
    public async Task When_NoRelationMayBeDeleted_Then_NothingIsSent()
    {
        // Arrange
        AllowDeletingRelations(false);
        _repository.GetInstance(InstanceId).Returns(InstanceWith(Relation("a", "p1", "b")));
        _repository.GetMetadata("b").Returns(Metadata("b", "class-b"));

        // Act
        var result = await Service().DeleteAllAsync(UseCaseId, InstanceId, null, Token());

        // Assert
        result.EventIds.ShouldBeEmpty();
        _outbox.Saved.ShouldBeEmpty();
    }

    [Fact]
    public async Task When_TheInstanceOfTheRelationsDoesNotExist_Then_NotFoundIsThrown()
    {
        // Arrange
        _repository.GetInstance(InstanceId).Returns((Instance?)null);

        // Act
        var act = () => Service().DeleteAllAsync(UseCaseId, InstanceId, null, Token());

        // Assert
        await act.ShouldThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task When_ARelationIsDeleted_Then_ItIsFoundAmongTheRelationsOfItsSubject_AndDeletedBasedOnIt()
    {
        // Arrange
        _repository.GetInstance(InstanceId).Returns(InstanceWith(
            Relation("a", "p1", "b"),
            Relation("a", "p2", "b")));
        _repository.GetMetadata("b").Returns(Metadata("b", "class-b"));

        // Act
        await Service().DeleteAsync(UseCaseId, InstanceId, "b", "p2", subjectVersion: 6, Token());

        // Assert
        var message = _outbox.Saved.ShouldHaveSingleItem();
        EventType(message).ShouldBe(GraphEventTypes.RelationUpserted);
        BasedOn(message).ShouldBe(6);
        Body<RelationUpserted>(message).ShouldSatisfyAllConditions(
            body => body.Status.ShouldBe(NodeStatus.Archived),
            body => body.Subject.ShouldBe("a"),
            body => body.Predicate.ShouldBe("p2"),
            body => body.Object.ShouldBe("b"));
        await _repository.DidNotReceive().GetInstances(Arg.Any<bool>(), Arg.Any<CancellationToken>());
        await _repository.DidNotReceive().GetInstance("b");
    }

    [Fact]
    public async Task When_TheRelationToDeleteDoesNotExist_Then_NothingIsSent()
    {
        // Arrange
        _repository.GetInstance(InstanceId).Returns(InstanceWith(Relation("a", "p1", "b")));

        // Act
        var act = () => Service().DeleteAsync(UseCaseId, InstanceId, "b", "p2", null, Token());

        // Assert
        await act.ShouldThrowAsync<NotFoundException>();
        _outbox.Saved.ShouldBeEmpty();
    }

    [Fact]
    public async Task When_TheSubjectOfTheRelationDoesNotExist_Then_NotFoundIsThrown()
    {
        // Arrange
        _repository.GetInstance(InstanceId).Returns((Instance?)null);

        // Act
        var act = () => Service().DeleteAsync(UseCaseId, InstanceId, "b", "p1", null, Token());

        // Assert
        await act.ShouldThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task When_RelationChangesAreApplied_Then_TheAllowedOnesAreSentAsOneBatchAndTheOthersNamed()
    {
        // Arrange: a and b are active in the use case, c is archived, the use case holds a-p1-b.
        StoredEnds(("a", false), ("b", false), ("c", true));
        _repository.GetRelationMemberships(Arg.Any<IReadOnlyCollection<(string, string, string)>>(), Arg.Any<CancellationToken>())
            .Returns([new RelationMembership { UseCaseId = UseCaseId, SubjectId = "a", PredicateUri = "p1", ObjectId = "b" }]);
        _accessRightHelper
            .CanCreateRelations("class-b", "class-a", Arg.Any<List<string>>(), Arg.Any<IEnumerable<AccessRight>>(), UseCaseId)
            .Returns(false);

        // Act
        var (outcomes, result) = await Service().ApplyAsync(UseCaseId,
            remove: [new RelationCommand("a", "p1", "b"), new RelationCommand("a", "p9", "b")],
            create: [new RelationCommand("a", "p2", "b", SubjectVersion: 2), new RelationCommand("b", "p2", "a"), new RelationCommand("a", "p2", "c"), new RelationCommand("a", "p2", "a")],
            Token());

        // Assert
        outcomes.Select(o => (o.Change, o.PredicateUri, o.Reason)).ShouldBe(
        [
            (RelationChangeKind.Remove, "p1", RelationSkipReason.None),
            (RelationChangeKind.Remove, "p9", RelationSkipReason.NotFound),
            (RelationChangeKind.Create, "p2", RelationSkipReason.None),
            (RelationChangeKind.Create, "p2", RelationSkipReason.Forbidden),
            (RelationChangeKind.Create, "p2", RelationSkipReason.NotFound),
            (RelationChangeKind.Create, "p2", RelationSkipReason.Invalid),
        ]);
        var message = _outbox.Messages.ShouldHaveSingleItem();
        message.BatchId.ShouldNotBeNull();
        message.Events.Select(saved => Body<RelationUpserted>(saved).Status).ShouldBe([NodeStatus.Archived, NodeStatus.Active]);
        BasedOn(message.Events[0]).ShouldBe(4);
        BasedOn(message.Events[1]).ShouldBe(2);
        result.EventIds.ShouldBe([message.BatchId!.Value.ToString("D")]);
    }

    [Fact]
    public async Task When_EveryRelationChangeIsSkipped_Then_NothingIsSent()
    {
        // Arrange
        StoredEnds(("a", false), ("b", false));
        AllowCreatingRelations(false);

        // Act
        var (outcomes, result) = await Service().ApplyAsync(UseCaseId, [], [new RelationCommand("a", "p1", "b")], Token());

        // Assert
        outcomes.ShouldHaveSingleItem().Status.ShouldBe(RelationOutcomeStatus.Skipped);
        result.EventIds.ShouldBeEmpty();
        _outbox.Messages.ShouldBeEmpty();
    }

    /// <summary>The ends the use case holds, each with its classification class-{id} and version 4.</summary>
    private void StoredEnds(params (string Id, bool Archived)[] ends) =>
        _repository.GetMetadataWithoutValues(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(ends.ToDictionary(
                end => end.Id,
                end => new InstanceMetaData
                {
                    Id = end.Id,
                    ClassificationId = $"class-{end.Id}",
                    Version = 4,
                    Status = end.Archived ? InstanceStatus.Archived : InstanceStatus.Active,
                }) as IReadOnlyDictionary<string, InstanceMetaData>);

    private void AllowDeletingRelations(bool allowed) =>
        _accessRightHelper
            .CanDeleteRelations(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<List<string>>(), Arg.Any<IEnumerable<AccessRight>>(), Arg.Any<Guid>())
            .Returns(allowed);

    private void AllowCreatingRelations(bool allowed) =>
        _accessRightHelper
            .CanCreateRelations(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<List<string>>(), Arg.Any<IEnumerable<AccessRight>>(), Arg.Any<Guid>())
            .Returns(allowed);

    private RelationService Service() => new(
        _repository,
        _metadata,
        _accessRightsProvider,
        _userGroupProvider,
        _accessRightHelper,
        _writer);

    private static Instance InstanceWith(params InstanceRelation[] relations) => new()
    {
        Id = InstanceId,
        ClassificationId = "class-a",
        Version = 5,
        Relations = [.. relations],
    };

    private static InstanceRelation Relation(string subjectId, string predicateUri, string objectId) => new()
    {
        SubjectId = subjectId,
        PredicateUri = predicateUri,
        ObjectId = objectId,
    };

    private static InstanceMetaData Metadata(string id, string classificationId, long version = 1) => new()
    {
        Id = id,
        ClassificationId = classificationId,
        Version = version,
    };
}
