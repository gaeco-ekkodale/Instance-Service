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
using Gaeco.Instance.Api.Messaging;
using Gaeco.Instance.Api.Services;
using Gaeco.Instance.Api.Tests.TestData;
using Gaeco.Instance.Api.Utilities.Interfaces;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Graph;
using Gaeco.Instance.Domain.Repositories;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace Gaeco.Instance.Api.Tests.Services;

/// <summary>
/// The rules of a reader of the state topics: what a <see cref="NodeState"/>,
/// <see cref="RelationState"/>, tombstone or <see cref="BatchApplied"/> does to the graph.
/// </summary>
public class GraphEventApplierTests
{
    private static readonly Guid UseCase = Guid.Parse("6f1c0000-0000-0000-0000-00000000000a");
    private static readonly Guid OtherUseCase = Guid.Parse("6f1c0000-0000-0000-0000-00000000000b");
    private const string Building = "https://ibpdi.datacat.org/class/Building";
    private const string Address = "https://ibpdi.datacat.org/class/Address";
    private const string BuildingName = "https://ibpdi.org/ontology/2.0/Building/Name";
    private const string GrossFloorArea = "https://ibpdi.org/ontology/2.0/Building/GrossFloorArea";
    private const string AddressHasBuilding = "https://ibpdi.org/ontology/2.0/addressHasBuilding";

    private const string BuildingId = "0f3c5a41-9d2e-4c7b-8a16-b5e2d8c41f90";
    private const string AddressId = "7b91e0c2-1d44-4a09-9f22-3c7ab0e5d118";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly IInstanceRepository _instances = Substitute.For<IInstanceRepository>();
    private readonly IGraphEventStore _store = Substitute.For<IGraphEventStore>();
    private readonly IGraphChangeNotifier _notifier = Substitute.For<IGraphChangeNotifier>();
    private readonly IBatchAppliedNotifier _batches = Substitute.For<IBatchAppliedNotifier>();
    private readonly RebuildChanges _rebuildChanges = new();

    // The use cases holding each node, with their generations, and the relations they hold, as stored
    // before the batch.
    private readonly Dictionary<string, Dictionary<Guid, long>> _members = [];
    private readonly List<RelationMembership> _relationMembers = [];
    private readonly GraphEventApplier _applier;

    public GraphEventApplierTests()
    {
        _store.WaitingFor(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<PendingRelation>>([]));
        _instances.GetMetadata(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((InstanceMetaData?)null);
        _instances.GetMetadataWithoutValues(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<string, InstanceMetaData>>(new Dictionary<string, InstanceMetaData>()));

        // The use cases holding nodes and relations, as the repository stores them.
        _instances.GetMemberships(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyDictionary<string, IReadOnlyDictionary<Guid, long>>>(call.Arg<IReadOnlyCollection<string>>()
                .Where(_members.ContainsKey)
                .ToDictionary(id => id, id => (IReadOnlyDictionary<Guid, long>)new Dictionary<Guid, long>(_members[id]))));
        _instances.GetRelationMemberships(
                Arg.Any<IReadOnlyCollection<(string SubjectId, string PredicateUri, string ObjectId)>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<RelationMembership>>(_relationMembers
                .Where(member => call.Arg<IReadOnlyCollection<(string SubjectId, string PredicateUri, string ObjectId)>>()
                    .Contains((member.SubjectId, member.PredicateUri, member.ObjectId)))
                .ToList()));

        // As the repository does: the state staged is the state stored from now on.
        _instances.StageNode(Arg.Any<InstanceMetaData?>(), Arg.Any<InstanceMetaData>())
            .Returns(call => call.ArgAt<InstanceMetaData>(1));

        _applier = new GraphEventApplier(NullLogger<GraphEventApplier>.Instance, _instances, _store, _notifier, _batches, _rebuildChanges);
    }

    // ── NodeUpserted ──────────────────────────────────────────────────────────

    [Fact]
    public async Task NodeState_OfANewNode_IsStoredWithItsValuesVersionAndStatus_AndAnnouncedWithItsCause()
    {
        // Arrange
        var state = State(version: 19, values: new() { [BuildingName] = "RIVERSIDE", [GrossFloorArea] = null }) with
        {
            Sources = new Dictionary<string, string> { [BuildingName] = "excel:42" },
        };

        // Act
        var outcome = await _applier.Apply(Node(state), Ct);
        await _applier.Flush(Ct);

        // Assert
        outcome.Status.ShouldBe(GraphEventStatus.Applied);
        _instances.Received(1).StageNode(Arg.Is<InstanceMetaData?>(existing => existing == null), Arg.Is<InstanceMetaData>(stored =>
            stored.Id == BuildingId
            && stored.Name == "RIVERSIDE"
            && stored.ClassificationId == Building
            && stored.Version == 19
            && stored.Status == InstanceStatus.Active
            // An explicitly empty value is shown like one never set.
            && stored.Properties.Count == 1 && stored.Properties[BuildingName] == "RIVERSIDE"
            // The source of each value is kept with it.
            && stored.Sources.Count == 1 && stored.Sources[BuildingName] == "excel:42"));
        _notifier.Received(1).NotifyChanged(UseCase, ChangedIds.Are(BuildingId), ChangedIds.Are(), ChangedIds.Are("e-1"));
    }

    [Fact]
    public async Task NodeState_IsAnnouncedOnlyOnceItIsWritten()
    {
        // Act
        await _applier.Apply(Node(State(version: 1)), Ct);

        // Assert
        _notifier.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task NodeState_OlderThanTheStoredOne_IsSkipped()
    {
        // Arrange: a redelivery after a newer state was applied.
        GivenStored(Stored(BuildingId, Building, "RIVERSIDE", version: 20));

        // Act
        var outcome = await _applier.Apply(Node(State(version: 19)), Ct);

        // Assert
        outcome.Status.ShouldBe(GraphEventStatus.Skipped);
        _instances.DidNotReceiveWithAnyArgs().StageNode(default, default!);
    }

    [Fact]
    public async Task NodeState_InTheStoredVersion_IsNotWrittenAgain_ButItsCauseIsAnnounced()
    {
        // Arrange: the router's echo of an edit that changed nothing, or a redelivery.
        GivenStored(Stored(BuildingId, Building, "RIVERSIDE", version: 20, values: new() { [BuildingName] = "RIVERSIDE" }));

        // Act
        var outcome = await _applier.Apply(Node(State(version: 20)), Ct);
        await _applier.Flush(Ct);

        // Assert
        outcome.Status.ShouldBe(GraphEventStatus.Skipped);
        _instances.DidNotReceiveWithAnyArgs().StageNode(default, default!);
        _notifier.Received(1).NotifyChanged(UseCase, ChangedIds.Are(BuildingId), ChangedIds.Are(), ChangedIds.Are("e-1"));
    }

    [Fact]
    public async Task NodeState_Archived_ChangesOnlyTheStatus_TheEdgesStay()
    {
        // Arrange
        GivenStored(Stored(BuildingId, Building, "RIVERSIDE", version: 3), Stored(AddressId, Address, "Bergstraße", version: 1));
        var archived = State(version: 4) with
        {
            Status = NodeStatus.Archived,
            Archived = new ArchiveInfo { By = "core-instance", At = DateTimeOffset.UtcNow, Cause = ArchiveCause.Manual },
        };

        // Act
        var outcome = await _applier.Apply(Node(archived), Ct);
        await _applier.Flush(Ct);

        // Assert
        outcome.Status.ShouldBe(GraphEventStatus.Applied);
        _instances.Received(1).StageNode(Arg.Any<InstanceMetaData?>(), Arg.Is<InstanceMetaData>(stored =>
            stored.Status == InstanceStatus.Archived && stored.ArchivedBy == "core-instance" && stored.ArchiveCause == ArchiveCause.Manual));
        _instances.DidNotReceiveWithAnyArgs().StageDeleteInstance(default!);
        _instances.DidNotReceiveWithAnyArgs().StageDeleteRelation(default!, default!, default!);
        await _instances.DidNotReceiveWithAnyArgs().GetRelations(default!, default);
        await _store.DidNotReceiveWithAnyArgs().Park(default!, default);

        // The clients drop the node with its relations.
        _notifier.Received(1).NotifyChanged(UseCase, ChangedIds.Are(), ChangedIds.Are(BuildingId), ChangedIds.Are("e-1"));
    }

    [Fact]
    public async Task NodeState_Restored_ChangesOnlyTheStatus_TheEdgesAreThereAlready()
    {
        // Arrange
        GivenStored(
            Stored(BuildingId, Building, "RIVERSIDE", version: 4, status: InstanceStatus.Archived),
            Stored(AddressId, Address, "Bergstraße", version: 1));

        // Act
        var outcome = await _applier.Apply(Node(State(version: 5)), Ct);
        await _applier.Flush(Ct);

        // Assert
        outcome.Status.ShouldBe(GraphEventStatus.Applied);
        _instances.Received(1).StageNode(Arg.Any<InstanceMetaData?>(), Arg.Is<InstanceMetaData>(stored => stored.Status == InstanceStatus.Active));
        _instances.DidNotReceiveWithAnyArgs().StageRelation(default!, default!, default!);

        // The clients read the node again with its relations.
        _notifier.Received(1).NotifyChanged(UseCase, ChangedIds.Are(BuildingId), ChangedIds.Are(), ChangedIds.Are("e-1"));
    }

    [Fact]
    public async Task NodeState_OfANewNode_DrawsTheRelationsParkedForIt_AlsoToAnArchivedNode()
    {
        // Arrange
        GivenStored(Stored(AddressId, Address, "Bergstraße", version: 2, status: InstanceStatus.Archived));
        GivenParked(Parked(AddressId, AddressHasBuilding, BuildingId));

        // Act
        await _applier.Apply(Node(State(version: 1)), Ct);
        await _applier.Flush(Ct);

        // Assert
        _instances.Received(1).StageRelation(AddressId, BuildingId, AddressHasBuilding);
        // The edge is written before its park goes, or a failed write would lose it.
        Received.InOrder(() =>
        {
            _instances.FlushStaged(Arg.Any<CancellationToken>());
            _store.Release(TriplesAre((AddressId, AddressHasBuilding, BuildingId)), Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task AState_UnderAKeyOfAnotherKind_IsRejectedRatherThanThrowing()
    {
        // Act
        var outcome = await _applier.Apply(new GraphStateMessage(Key(GraphKeys.Node(BuildingId)), UseCase, Batch()), Ct);
        await _applier.Flush(Ct);

        // Assert
        outcome.Status.ShouldBe(GraphEventStatus.Rejected);
        _notifier.ReceivedCalls().ShouldBeEmpty();
        _batches.DidNotReceiveWithAnyArgs().NotifyApplied(default!, default!, default);
    }

    // ── node tombstone ────────────────────────────────────────────────────────

    [Fact]
    public async Task NodeTombstone_DeletesTheNode_AndTheFlushForgetsWhatWasParkedAtIt()
    {
        // Arrange
        GivenStored(Stored(BuildingId, Building, "RIVERSIDE"));
        GivenParked(Parked(AddressId, AddressHasBuilding, BuildingId));

        // Act
        var outcome = await _applier.Apply(new GraphStateMessage(Key(GraphKeys.Node(BuildingId)), UseCase, null), Ct);
        await _applier.Flush(Ct);

        // Assert
        outcome.Status.ShouldBe(GraphEventStatus.Applied);
        _instances.Received(1).StageDeleteInstance(BuildingId);
        await _store.Received(1).ReleaseTouching(
            Arg.Is<IEnumerable<string>>(ids => ids.Single() == BuildingId), Arg.Any<CancellationToken>());
        _notifier.Received(1).NotifyChanged(UseCase, ChangedIds.Are(), ChangedIds.Are(BuildingId), ChangedIds.Are());
    }

    [Fact]
    public async Task NodeTombstone_OfAnArchivedNode_DeletesItWithItsEdges()
    {
        // Arrange
        GivenStored(Stored(BuildingId, Building, "RIVERSIDE", status: InstanceStatus.Archived));

        // Act
        var outcome = await _applier.Apply(new GraphStateMessage(Key(GraphKeys.Node(BuildingId)), UseCase, null), Ct);
        await _applier.Flush(Ct);

        // Assert: deleting the vertex deletes its edges.
        outcome.Status.ShouldBe(GraphEventStatus.Applied);
        _instances.Received(1).StageDeleteInstance(BuildingId);
        _notifier.Received(1).NotifyChanged(UseCase, ChangedIds.Are(), ChangedIds.Are(BuildingId), ChangedIds.Are());
    }

    [Fact]
    public async Task NodeTombstone_OfANodeNotStoredHere_DeletesNothing_ButReleasesWhatIsParkedAtIt()
    {
        // Arrange: e.g. of a use case this service has deleted already.
        GivenStored();
        GivenParked(Parked(AddressId, AddressHasBuilding, BuildingId));

        // Act
        var outcome = await _applier.Apply(new GraphStateMessage(Key(GraphKeys.Node(BuildingId)), UseCase, null), Ct);
        await _applier.Flush(Ct);

        // Assert
        outcome.Status.ShouldBe(GraphEventStatus.Skipped);
        _instances.DidNotReceiveWithAnyArgs().StageDeleteInstance(default!);
        await _store.Received(1).ReleaseTouching(
            Arg.Is<IEnumerable<string>>(ids => ids.Single() == BuildingId), Arg.Any<CancellationToken>());
        _notifier.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task NodeTombstone_AfterTheNodeWasWrittenInTheBatch_TheWriteIsFlushedFirst()
    {
        // Act
        await _applier.Apply(Node(State(version: 1)), Ct);
        await _applier.Apply(new GraphStateMessage(Key(GraphKeys.Node(BuildingId)), UseCase, null), Ct);

        // Assert
        Received.InOrder(() =>
        {
            _instances.StageNode(Arg.Any<InstanceMetaData?>(), Arg.Any<InstanceMetaData>());
            _instances.FlushStaged(Arg.Any<CancellationToken>());
            _instances.StageDeleteInstance(BuildingId);
        });
    }

    // ── RelationUpserted ──────────────────────────────────────────────────────

    [Fact]
    public async Task RelationState_WithBothEndsActive_IsDrawn()
    {
        // Arrange
        GivenStored(Stored(AddressId, Address, "Bergstraße"), Stored(BuildingId, Building, "RIVERSIDE"));

        // Act
        var outcome = await _applier.Apply(Relation(), Ct);
        await _applier.Flush(Ct);

        // Assert
        outcome.Status.ShouldBe(GraphEventStatus.Applied);
        _instances.Received(1).StageRelation(AddressId, BuildingId, AddressHasBuilding);
        _notifier.Received(1).NotifyChanged(UseCase, ChangedIds.Are(AddressId, BuildingId), ChangedIds.Are(), ChangedIds.Are("e-2"));
    }

    [Fact]
    public async Task RelationState_WithAnEndMissing_IsParked_AndItsCauseAnnounced()
    {
        // Arrange: the other end has not arrived.
        GivenStored(Stored(AddressId, Address, "Bergstraße"));

        // Act
        var outcome = await _applier.Apply(Relation(), Ct);
        await _applier.Flush(Ct);

        // Assert
        outcome.Status.ShouldBe(GraphEventStatus.Deferred);
        await _store.Received(1).Park(ParksAre((AddressId, AddressHasBuilding, BuildingId)), Arg.Any<CancellationToken>());
        _instances.DidNotReceiveWithAnyArgs().StageRelation(default!, default!, default!);
        _notifier.Received(1).NotifyChanged(UseCase, ChangedIds.Are(), ChangedIds.Are(), ChangedIds.Are("e-2"));
    }

    [Fact]
    public async Task RelationState_WithAnEndArchived_IsDrawn_NotParked()
    {
        // Arrange: the reads leave out the edge while the end is archived.
        GivenStored(Stored(AddressId, Address, "Bergstraße"), Stored(BuildingId, Building, "RIVERSIDE", status: InstanceStatus.Archived));

        // Act
        var outcome = await _applier.Apply(Relation(), Ct);
        await _applier.Flush(Ct);

        // Assert
        outcome.Status.ShouldBe(GraphEventStatus.Applied);
        _instances.Received(1).StageRelation(AddressId, BuildingId, AddressHasBuilding);
        await _store.DidNotReceiveWithAnyArgs().Park(default!, default);
    }

    [Fact]
    public async Task RelationState_ParkedAlready_IsNotParkedAgain()
    {
        // Arrange
        GivenStored(Stored(AddressId, Address, "Bergstraße"));
        GivenParked(Parked(AddressId, AddressHasBuilding, BuildingId));

        // Act
        await _applier.Apply(Relation(), Ct);
        await _applier.Flush(Ct);

        // Assert
        await _store.DidNotReceiveWithAnyArgs().Park(default!, default);
    }

    [Fact]
    public async Task RelationState_LetsAnUnnamedEndBorrowTheNameOfTheOther()
    {
        // Arrange
        var address = Stored(AddressId, Address, InstanceNaming.Fallback);
        GivenStored(address, Stored(BuildingId, Building, "RIVERSIDE"));

        // Act
        await _applier.Apply(Relation(), Ct);

        // Assert
        _instances.Received(1).StageName(address, "RIVERSIDE");
    }

    [Fact]
    public async Task RelationState_InAPreparedBatch_LetsAnUnnamedEndBorrowTheName_WithTheValuesItIsStoredWith()
    {
        // Arrange: the batch reads the ends without their values.
        var address = Stored(AddressId, Address, InstanceNaming.Fallback, values: new() { ["street"] = "Bergstraße" });
        GivenStored(address, Stored(BuildingId, Building, "RIVERSIDE"));
        var message = Relation();

        // Act
        await _applier.Prepare([message], Ct);
        await _applier.Apply(message, Ct);

        // Assert: the values are read with the batch, not by the relation.
        _instances.Received(1).StageName(address, "RIVERSIDE");
        _instances.Received(1).StageRelation(AddressId, BuildingId, AddressHasBuilding);
        await _instances.DidNotReceive().GetMetadata(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RelationState_ParkedBeforeTheMissingNodeArrives_IsDrawnByIt_AndNeverWrittenAsParked()
    {
        // Arrange: the relation comes first, then the node in the same batch.
        GivenStored(Stored(AddressId, Address, "Bergstraße"));

        // Act
        await _applier.Apply(Relation(), Ct);
        await _applier.Apply(Node(State(version: 1)), Ct);
        await _applier.Flush(Ct);

        // Assert
        _instances.Received(1).StageRelation(AddressId, BuildingId, AddressHasBuilding);
        await _store.DidNotReceiveWithAnyArgs().Park(default!, default);
    }

    // ── relation tombstone ────────────────────────────────────────────────────

    [Fact]
    public async Task RelationTombstone_RemovesTheEdge_AndTheFlushReleasesItsPark()
    {
        // Arrange
        GivenStored(Stored(AddressId, Address, "Bergstraße"), Stored(BuildingId, Building, "RIVERSIDE"));
        GivenParked(Parked(AddressId, AddressHasBuilding, BuildingId));

        // Act
        var outcome = await _applier.Apply(
            new GraphStateMessage(Key(GraphKeys.Relation(AddressId, AddressHasBuilding, BuildingId)), UseCase, null), Ct);
        await _applier.Flush(Ct);

        // Assert
        outcome.Status.ShouldBe(GraphEventStatus.Applied);
        _instances.Received(1).StageDeleteRelation(AddressId, BuildingId, AddressHasBuilding);
        await _store.Received(1).Release(TriplesAre((AddressId, AddressHasBuilding, BuildingId)), Arg.Any<CancellationToken>());
        _notifier.Received(1).NotifyChanged(UseCase, ChangedIds.Are(AddressId, BuildingId), ChangedIds.Are(), ChangedIds.Are());
    }

    [Fact]
    public async Task RelationTombstone_WithAnEndNotStoredHere_DeletesNoEdge_ButReleasesItsPark()
    {
        // Arrange: the node went before, e.g. with its use case or by its own tombstone.
        GivenStored(Stored(AddressId, Address, "Bergstraße"));
        GivenParked(Parked(AddressId, AddressHasBuilding, BuildingId));

        // Act
        var outcome = await _applier.Apply(
            new GraphStateMessage(Key(GraphKeys.Relation(AddressId, AddressHasBuilding, BuildingId)), UseCase, null), Ct);
        await _applier.Flush(Ct);

        // Assert
        outcome.Status.ShouldBe(GraphEventStatus.Skipped);
        _instances.DidNotReceiveWithAnyArgs().StageDeleteRelation(default!, default!, default!);
        await _store.Received(1).Release(TriplesAre((AddressId, AddressHasBuilding, BuildingId)), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RelationTombstone_AfterTheTombstoneOfItsNodeInTheBatch_DeletesNoEdge()
    {
        // Arrange: the router deletes a use case node by node, then relation by relation.
        GivenStored(Stored(AddressId, Address, "Bergstraße"), Stored(BuildingId, Building, "RIVERSIDE"));

        // Act
        await _applier.Apply(new GraphStateMessage(Key(GraphKeys.Node(BuildingId)), UseCase, null), Ct);
        var outcome = await _applier.Apply(
            new GraphStateMessage(Key(GraphKeys.Relation(AddressId, AddressHasBuilding, BuildingId)), UseCase, null), Ct);

        // Assert: deleting the vertex deletes its edges.
        outcome.Status.ShouldBe(GraphEventStatus.Skipped);
        _instances.Received(1).StageDeleteInstance(BuildingId);
        _instances.DidNotReceiveWithAnyArgs().StageDeleteRelation(default!, default!, default!);
    }

    [Fact]
    public async Task RelationTombstone_ThenTheRelationAgainInTheBatch_TheDeletionIsWrittenFirst()
    {
        // Arrange
        GivenStored(Stored(AddressId, Address, "Bergstraße"), Stored(BuildingId, Building, "RIVERSIDE"));

        // Act
        await _applier.Apply(new GraphStateMessage(Key(GraphKeys.Relation(AddressId, AddressHasBuilding, BuildingId)), UseCase, null), Ct);
        await _applier.Apply(Relation(), Ct);

        // Assert
        Received.InOrder(() =>
        {
            _instances.StageDeleteRelation(AddressId, BuildingId, AddressHasBuilding);
            _instances.FlushStaged(Arg.Any<CancellationToken>());
            _instances.StageRelation(AddressId, BuildingId, AddressHasBuilding);
        });
    }

    // ── one graph, held by several use cases ──────────────────────────────────

    [Fact]
    public async Task NodeState_OnTheTopicsOfTwoUseCases_IsStoredOnce_AndHeldByBoth()
    {
        // Act: the router publishes the same state to both use cases that may read it.
        await _applier.Prepare([Node(State(version: 3)), Node(State(version: 3), OtherUseCase)], Ct);
        var first = await _applier.Apply(Node(State(version: 3)), Ct);
        var second = await _applier.Apply(Node(State(version: 3), OtherUseCase), Ct);
        await _applier.Flush(Ct);

        // Assert
        first.Status.ShouldBe(GraphEventStatus.Applied);
        second.Status.ShouldBe(GraphEventStatus.Skipped);
        _instances.ReceivedWithAnyArgs(1).StageNode(default, default!);
        _instances.Received(1).StageMembership(UseCase, BuildingId, true);
        _instances.Received(1).StageMembership(OtherUseCase, BuildingId, true);
        _notifier.Received(1).NotifyChanged(UseCase, ChangedIds.Are(BuildingId), ChangedIds.Are(), ChangedIds.Are("e-1"));
        _notifier.Received(1).NotifyChanged(OtherUseCase, ChangedIds.Are(BuildingId), ChangedIds.Are(), ChangedIds.Are("e-1"));
    }

    [Fact]
    public async Task NodeState_Archived_OnTheTopicOfAnotherUseCaseFirst_IsAnnouncedToEveryUseCaseHoldingIt()
    {
        // Arrange
        GivenStored(Stored(BuildingId, Building, "RIVERSIDE", version: 3));
        GivenHeld(BuildingId, UseCase, OtherUseCase);
        var archived = State(version: 4) with
        {
            Status = NodeStatus.Archived,
            Archived = new ArchiveInfo { By = "core-instance", At = DateTimeOffset.UtcNow, Cause = ArchiveCause.Manual },
        };

        // Act: the other use case's topic is read first; on this one's, the version is stored already.
        await _applier.Apply(Node(archived, OtherUseCase), Ct);
        await _applier.Flush(Ct);
        GivenStored(Stored(BuildingId, Building, "RIVERSIDE", version: 4, status: InstanceStatus.Archived));
        var second = await _applier.Apply(Node(archived), Ct);
        await _applier.Flush(Ct);

        // Assert
        second.Status.ShouldBe(GraphEventStatus.Skipped);
        _notifier.Received(1).NotifyChanged(OtherUseCase, ChangedIds.Are(), ChangedIds.Are(BuildingId), ChangedIds.Are("e-1"));
        _notifier.Received(1).NotifyChanged(UseCase, ChangedIds.Are(), ChangedIds.Are(BuildingId), ChangedIds.Are());
    }

    [Fact]
    public async Task NodeState_OfAUseCaseHoldingTheNodeAlready_DoesNotStageItsMembershipAgain()
    {
        // Arrange
        GivenStored(Stored(BuildingId, Building, "RIVERSIDE", version: 3, values: new() { [BuildingName] = "RIVERSIDE" }));
        GivenHeld(BuildingId, UseCase);

        // Act
        await _applier.Apply(Node(State(version: 3)), Ct);
        await _applier.Flush(Ct);

        // Assert
        _instances.DidNotReceiveWithAnyArgs().StageMembership(default!, default!, default);
        _instances.DidNotReceiveWithAnyArgs().StageNode(default, default!);
    }

    [Fact]
    public async Task NodeState_UnchangedInARebuild_OnlyMovesTheGenerationOfItsUseCase_AndIsNotAnnounced()
    {
        // Arrange
        GivenStored(Stored(BuildingId, Building, "RIVERSIDE", version: 3, values: new() { [BuildingName] = "RIVERSIDE" }));
        _members[BuildingId] = new() { [UseCase] = 1, [OtherUseCase] = 1 };

        // Act
        var outcome = await _applier.Apply(Node(State(version: 3)) with { Generation = 2, Rebuilding = true }, Ct);
        await _applier.Flush(Ct);

        // Assert
        outcome.Status.ShouldBe(GraphEventStatus.Skipped);
        _instances.Received(1).StageMembership(UseCase, BuildingId, true, 2);
        _instances.ReceivedWithAnyArgs(1).StageMembership(default!, default!, default, default);
        _instances.DidNotReceiveWithAnyArgs().StageNode(default, default!);
        _notifier.ReceivedCalls().ShouldBeEmpty();
        _rebuildChanges.Take(UseCase).ShouldBeFalse();
    }

    [Fact]
    public async Task NodeState_UnchangedAndHeldInItsGeneration_AnnouncesOnlyItsCause()
    {
        // Arrange: the router's echo of an edit that changed nothing.
        GivenStored(Stored(BuildingId, Building, "RIVERSIDE", version: 3, values: new() { [BuildingName] = "RIVERSIDE" }));
        _members[BuildingId] = new() { [UseCase] = 2 };

        // Act
        await _applier.Apply(Node(State(version: 3)) with { Generation = 2 }, Ct);
        await _applier.Flush(Ct);

        // Assert
        _instances.DidNotReceiveWithAnyArgs().StageMembership(default!, default!, default, default);
        _notifier.Received(1).NotifyChanged(UseCase, ChangedIds.Are(), ChangedIds.Are(), ChangedIds.Are("e-1"));
    }

    [Fact]
    public async Task NodeState_ChangedInARebuild_IsWrittenInTheNewGeneration_AndRecordedForTheEndOfTheRebuild()
    {
        // Arrange
        GivenStored(Stored(BuildingId, Building, "RIVERSIDE", version: 3, values: new() { [BuildingName] = "RIVERSIDE" }));
        _members[BuildingId] = new() { [UseCase] = 1 };

        // Act
        var outcome = await _applier.Apply(Node(State(version: 4)) with { Generation = 2, Rebuilding = true }, Ct);
        await _applier.Flush(Ct);

        // Assert
        outcome.Status.ShouldBe(GraphEventStatus.Applied);
        _instances.Received(1).StageMembership(UseCase, BuildingId, true, 2);
        _instances.ReceivedWithAnyArgs(1).StageNode(default, default!);
        // The clients are told once, when the rebuild ends.
        _notifier.ReceivedCalls().ShouldBeEmpty();
        _rebuildChanges.Take(UseCase).ShouldBeTrue();
    }

    [Fact]
    public async Task NodeState_ChangedInARebuildOfAnotherUseCase_IsAnnouncedAsUsual()
    {
        // Arrange
        GivenStored(Stored(BuildingId, Building, "RIVERSIDE", version: 3, values: new() { [BuildingName] = "RIVERSIDE" }));
        _members[BuildingId] = new() { [UseCase] = 1 };

        // Act: the other use case is rebuilt, this one is read on.
        await _applier.Apply(Node(State(version: 3), OtherUseCase) with { Generation = 5, Rebuilding = true }, Ct);
        await _applier.Apply(Node(State(version: 4)) with { Generation = 1 }, Ct);
        await _applier.Flush(Ct);

        // Assert
        _notifier.Received(1).NotifyChanged(UseCase, ChangedIds.Are(BuildingId), ChangedIds.Are(), ChangedIds.Are("e-1"));
        _notifier.DidNotReceive().NotifyChanged(OtherUseCase, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<IReadOnlyCollection<string>>());
        _rebuildChanges.Take(OtherUseCase).ShouldBeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NodeState_OfTheSameVersion_WithOtherReadableValues_AddsThem_WhicheverTopicComesFirst(bool fullFirst)
    {
        // Arrange: one use case may read the name only, the other also the area.
        var nameOnly = State(version: 7, values: new() { [BuildingName] = "RIVERSIDE" });
        var withArea = State(version: 7, values: new() { [BuildingName] = "RIVERSIDE", [GrossFloorArea] = "1200" });
        var (firstState, firstUseCase, secondState, secondUseCase) = fullFirst
            ? (withArea, OtherUseCase, nameOnly, UseCase)
            : (nameOnly, UseCase, withArea, OtherUseCase);

        // Act
        await _applier.Apply(Node(firstState, firstUseCase), Ct);
        await _applier.Apply(Node(secondState, secondUseCase), Ct);
        await _applier.Flush(Ct);

        // Assert: the values stored last are the union; the area is shown only where it may be read.
        var staged = _instances.ReceivedCalls()
            .Where(call => call.GetMethodInfo().Name == nameof(IInstanceRepository.StageNode))
            .Select(call => (InstanceMetaData)call.GetArguments()[1]!)
            .ToList();
        staged.Last().Properties.ShouldBe(new Dictionary<string, string> { [BuildingName] = "RIVERSIDE", [GrossFloorArea] = "1200" }, ignoreOrder: true);
        staged.Last().Version.ShouldBe(7);
        staged.Count.ShouldBe(fullFirst ? 1 : 2);
    }

    [Fact]
    public async Task NodeState_OfANewerVersion_ReplacesTheValues_WithThoseOfItsTopic()
    {
        // Arrange: the area was readable in the version before; the newer one comes first on the
        // topic of a use case that may not read it.
        GivenStored(Stored(BuildingId, Building, "RIVERSIDE", version: 7, values: new() { [BuildingName] = "RIVERSIDE", [GrossFloorArea] = "1200" }));

        // Act
        await _applier.Apply(Node(State(version: 8, values: new() { [BuildingName] = "RIVERSIDE 2" })), Ct);
        await _applier.Flush(Ct);

        // Assert
        _instances.Received(1).StageNode(Arg.Any<InstanceMetaData?>(), Arg.Is<InstanceMetaData>(stored =>
            stored.Version == 8 && stored.Properties.Count == 1 && stored.Properties[BuildingName] == "RIVERSIDE 2"));
    }

    [Fact]
    public async Task NodeTombstone_OfOneUseCase_KeepsTheNodeForTheOther()
    {
        // Arrange
        GivenStored(Stored(BuildingId, Building, "RIVERSIDE"));
        GivenHeld(BuildingId, UseCase, OtherUseCase);
        GivenParked(Parked(AddressId, AddressHasBuilding, BuildingId));

        // Act
        var outcome = await _applier.Apply(new GraphStateMessage(Key(GraphKeys.Node(BuildingId)), UseCase, null), Ct);
        await _applier.Flush(Ct);

        // Assert: only the use case lets go; nothing parked is released.
        outcome.Status.ShouldBe(GraphEventStatus.Applied);
        _instances.Received(1).StageMembership(UseCase, BuildingId, false);
        _instances.DidNotReceiveWithAnyArgs().StageDeleteInstance(default!);
        await _store.DidNotReceiveWithAnyArgs().ReleaseTouching(default(IEnumerable<string>)!, default);
        _notifier.Received(1).NotifyChanged(UseCase, ChangedIds.Are(), ChangedIds.Are(BuildingId), ChangedIds.Are());
        _notifier.DidNotReceive().NotifyChanged(OtherUseCase, Arg.Any<IReadOnlyCollection<string>?>(), Arg.Any<IReadOnlyCollection<string>?>(), Arg.Any<IReadOnlyCollection<string>?>());
    }

    [Fact]
    public async Task NodeTombstones_OfBothUseCases_DeleteTheNode_WithTheSecond()
    {
        // Arrange
        GivenStored(Stored(BuildingId, Building, "RIVERSIDE"));
        GivenHeld(BuildingId, UseCase, OtherUseCase);

        // Act
        var first = await _applier.Apply(new GraphStateMessage(Key(GraphKeys.Node(BuildingId)), UseCase, null), Ct);
        _instances.DidNotReceiveWithAnyArgs().StageDeleteInstance(default!);
        var second = await _applier.Apply(new GraphStateMessage(Key(GraphKeys.Node(BuildingId)), OtherUseCase, null), Ct);
        await _applier.Flush(Ct);

        // Assert
        first.Status.ShouldBe(GraphEventStatus.Applied);
        second.Status.ShouldBe(GraphEventStatus.Applied);
        _instances.Received(1).StageDeleteInstance(BuildingId);
        _notifier.Received(1).NotifyChanged(OtherUseCase, ChangedIds.Are(), ChangedIds.Are(BuildingId), ChangedIds.Are());
    }

    [Fact]
    public async Task NodeTombstone_LetsGoOfTheNodeOnly_TheRelationsAtItGoWithTheirOwnTombstones()
    {
        // Arrange: the node stays for the other use case; the use case holds a relation at it.
        GivenStored(Stored(AddressId, Address, "Bergstraße"), Stored(BuildingId, Building, "RIVERSIDE"));
        GivenHeld(BuildingId, UseCase, OtherUseCase);
        GivenRelationHeld(AddressId, AddressHasBuilding, BuildingId, UseCase);
        var messages = new[]
        {
            new GraphStateMessage(Key(GraphKeys.Node(BuildingId)), UseCase, null),
            new GraphStateMessage(Key(GraphKeys.Relation(AddressId, AddressHasBuilding, BuildingId)), UseCase, null),
        };

        // Act
        await _applier.Prepare(messages, Ct);
        await _applier.Apply(messages[0], Ct);

        // Assert: the node tombstone leaves the relation as it is.
        _instances.Received(1).StageMembership(UseCase, BuildingId, false);
        _instances.DidNotReceiveWithAnyArgs().StageRelationMembership(default!, default!, default!, default!, default, default);
        _instances.DidNotReceiveWithAnyArgs().StageDeleteRelation(default!, default!, default!);

        // Act: the tombstone of the relation lets go of it and deletes its edge.
        await _applier.Apply(messages[1], Ct);
        await _applier.Flush(Ct);

        // Assert
        _instances.Received(1).StageRelationMembership(UseCase, AddressId, AddressHasBuilding, BuildingId, false);
        _instances.Received(1).StageDeleteRelation(AddressId, BuildingId, AddressHasBuilding);
        _instances.DidNotReceiveWithAnyArgs().StageDeleteInstance(default!);
    }

    [Fact]
    public async Task NodeTombstone_DeletingTheNode_TheRelationsAtItAreReadAgain_SoTheyCanBeHeldAgainInTheBatch()
    {
        // Arrange: the use case alone holds the node and a relation at it; deleting the node deletes
        // what the use cases hold of the relation.
        GivenStored(Stored(AddressId, Address, "Bergstraße"), Stored(BuildingId, Building, "RIVERSIDE"));
        GivenHeld(BuildingId, UseCase);
        GivenRelationHeld(AddressId, AddressHasBuilding, BuildingId, UseCase);
        _instances.When(instances => instances.FlushStaged(Arg.Any<CancellationToken>()))
            .Do(_ => _relationMembers.RemoveAll(member => member.ObjectId == BuildingId));
        var messages = new[] { new GraphStateMessage(Key(GraphKeys.Node(BuildingId)), UseCase, null), Node(State(version: 2)), Relation() };

        // Act
        await _applier.Prepare(messages, Ct);
        foreach (var message in messages)
            await _applier.Apply(message, Ct);
        await _applier.Flush(Ct);

        // Assert
        _instances.Received(1).StageDeleteInstance(BuildingId);
        _instances.Received(1).StageRelationMembership(
            Arg.Is(UseCase), Arg.Is(AddressId), Arg.Is(AddressHasBuilding), Arg.Is(BuildingId), Arg.Is(true), Arg.Any<long>());
        _instances.Received(1).StageRelation(AddressId, BuildingId, AddressHasBuilding);
    }

    [Fact]
    public async Task RelationState_OnTheTopicsOfTwoUseCases_IsHeldByBoth()
    {
        // Arrange
        GivenStored(Stored(AddressId, Address, "Bergstraße"), Stored(BuildingId, Building, "RIVERSIDE"));

        // Act
        await _applier.Apply(Relation(), Ct);
        await _applier.Apply(Relation(OtherUseCase), Ct);
        await _applier.Flush(Ct);

        // Assert
        _instances.Received(1).StageRelationMembership(UseCase, AddressId, AddressHasBuilding, BuildingId, true);
        _instances.Received(1).StageRelationMembership(OtherUseCase, AddressId, AddressHasBuilding, BuildingId, true);
        _notifier.Received(1).NotifyChanged(OtherUseCase, ChangedIds.Are(AddressId, BuildingId), ChangedIds.Are(), ChangedIds.Are("e-2"));
    }

    [Fact]
    public async Task RelationState_HeldByAnotherUseCase_IsNotDrawnAgain()
    {
        // Arrange: the edge is there since the other use case's topic delivered it.
        GivenStored(Stored(AddressId, Address, "Bergstraße"), Stored(BuildingId, Building, "RIVERSIDE"));
        GivenRelationHeld(AddressId, AddressHasBuilding, BuildingId, OtherUseCase);

        // Act
        var outcome = await _applier.Apply(Relation(), Ct);
        await _applier.Flush(Ct);

        // Assert
        outcome.Status.ShouldBe(GraphEventStatus.Applied);
        _instances.Received(1).StageRelationMembership(UseCase, AddressId, AddressHasBuilding, BuildingId, true);
        _instances.DidNotReceiveWithAnyArgs().StageRelation(default!, default!, default!);
        _notifier.Received(1).NotifyChanged(UseCase, ChangedIds.Are(AddressId, BuildingId), ChangedIds.Are(), ChangedIds.Are("e-2"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RelationState_HeldByItsUseCaseAlready_OnlyMovesTheGeneration_AndAnnouncesOnlyItsCauseOutsideARebuild(bool rebuilding)
    {
        // Arrange
        GivenStored(Stored(AddressId, Address, "Bergstraße"), Stored(BuildingId, Building, "RIVERSIDE"));
        GivenRelationHeldIn(1, AddressId, AddressHasBuilding, BuildingId, UseCase);

        // Act
        var outcome = await _applier.Apply(Relation() with { Generation = 2, Rebuilding = rebuilding }, Ct);
        await _applier.Flush(Ct);

        // Assert
        outcome.Status.ShouldBe(GraphEventStatus.Skipped);
        _instances.Received(1).StageRelationMembership(UseCase, AddressId, AddressHasBuilding, BuildingId, true, 2);
        _instances.DidNotReceiveWithAnyArgs().StageRelation(default!, default!, default!);
        if (rebuilding)
            _notifier.ReceivedCalls().ShouldBeEmpty();
        else
            _notifier.Received(1).NotifyChanged(UseCase, ChangedIds.Are(), ChangedIds.Are(), ChangedIds.Are("e-2"));
    }

    [Fact]
    public async Task RelationTombstone_OfOneUseCase_KeepsTheEdgeForTheOther_AndTheLastDeletesIt()
    {
        // Arrange
        GivenStored(Stored(AddressId, Address, "Bergstraße"), Stored(BuildingId, Building, "RIVERSIDE"));
        GivenRelationHeld(AddressId, AddressHasBuilding, BuildingId, UseCase, OtherUseCase);
        var tombstone = new GraphStateMessage(Key(GraphKeys.Relation(AddressId, AddressHasBuilding, BuildingId)), UseCase, null);

        // Act
        var first = await _applier.Apply(tombstone, Ct);
        _instances.DidNotReceiveWithAnyArgs().StageDeleteRelation(default!, default!, default!);
        var second = await _applier.Apply(tombstone with { UseCase = OtherUseCase }, Ct);
        await _applier.Flush(Ct);

        // Assert
        first.Status.ShouldBe(GraphEventStatus.Applied);
        second.Status.ShouldBe(GraphEventStatus.Applied);
        _instances.Received(1).StageRelationMembership(UseCase, AddressId, AddressHasBuilding, BuildingId, false);
        _instances.Received(1).StageRelationMembership(OtherUseCase, AddressId, AddressHasBuilding, BuildingId, false);
        _instances.Received(1).StageDeleteRelation(AddressId, BuildingId, AddressHasBuilding);
    }

    // ── BatchApplied ──────────────────────────────────────────────────────────

    [Fact]
    public async Task BatchApplied_NamesItsBatchAsACause_AndTellsTheClientsOfTheUseCase()
    {
        // Arrange
        var batch = Batch();
        var at = DateTimeOffset.UtcNow;

        // Act
        var outcome = await _applier.Apply(new GraphStateMessage(Key(GraphKeys.Batch("upload-42")), UseCase, batch, at), Ct);
        await _applier.Flush(Ct);

        // Assert
        outcome.Status.ShouldBe(GraphEventStatus.Applied);
        _batches.Received(1).NotifyApplied(UseCase, batch, at);
        _notifier.Received(1).NotifyChanged(UseCase,
            Arg.Is<IReadOnlyCollection<string>>(ids => ids.Count == 0), Arg.Is<IReadOnlyCollection<string>>(ids => ids.Count == 0),
            Arg.Is<IReadOnlyCollection<string>>(causes => causes.SequenceEqual(new[] { "upload-42" })));
        _instances.ReceivedCalls().Where(call => call.GetMethodInfo().Name.StartsWith("Stage")).ShouldBeEmpty();
    }

    [Fact]
    public async Task BatchApplied_ReadAgainInARebuild_IsNotAnnounced()
    {
        // Act
        await _applier.Apply(new GraphStateMessage(Key(GraphKeys.Batch("upload-42")), UseCase, Batch(), DateTimeOffset.UtcNow, Generation: 2, Rebuilding: true), Ct);
        await _applier.Flush(Ct);

        // Assert
        _batches.ReceivedCalls().ShouldBeEmpty();
        _notifier.ReceivedCalls().ShouldBeEmpty();
    }

    // ── batch ─────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Prepare_ReadsTheNodesOfTheBatchOnce_SoTheMessagesLookNothingUp()
    {
        // Arrange
        GivenStored(Stored(AddressId, Address, "Bergstraße"), Stored(BuildingId, Building, "RIVERSIDE"));
        var messages = new[] { Node(State(version: 2)), Relation() };

        // Act
        await _applier.Prepare(messages, Ct);
        foreach (var message in messages)
            await _applier.Apply(message, Ct);

        // Assert: only the node with a state is read with its values.
        await _instances.Received(1).GetMetadata(
            Arg.Is<IReadOnlyCollection<string>>(ids => ids.SequenceEqual(new[] { BuildingId })), Arg.Any<CancellationToken>());
        await _instances.Received(1).GetMetadataWithoutValues(
            Arg.Is<IReadOnlyCollection<string>>(ids => ids.SequenceEqual(new[] { AddressId })), Arg.Any<CancellationToken>());
        await _instances.DidNotReceive().GetMetadata(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Prepare_ReadsTheParkedRelationsOfTheBatchOnce()
    {
        // Arrange: the building arrives.
        GivenStored(Stored(AddressId, Address, "Bergstraße"));
        GivenParked(Parked(AddressId, AddressHasBuilding, BuildingId));
        var messages = new[] { Node(State(version: 2)), Node(State(version: 2) with { NodeId = AddressId, Classification = Address }) };

        // Act
        await _applier.Prepare(messages, Ct);
        foreach (var message in messages)
            await _applier.Apply(message, Ct);
        await _applier.Flush(Ct);

        // Assert
        await _store.Received(1).WaitingFor(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>());
        _instances.Received(1).StageRelation(AddressId, BuildingId, AddressHasBuilding);
    }

    [Fact]
    public async Task Prepare_ReadsTheOtherEndsOfTheRelationsANewNodeDraws_SoDrawingLooksNothingUp()
    {
        // Arrange: the building arrives; the address it is parked for is not in the batch.
        GivenStored(Stored(AddressId, Address, "Bergstraße"));
        GivenParked(Parked(AddressId, AddressHasBuilding, BuildingId));
        var message = Node(State(version: 1));

        // Act
        await _applier.Prepare([message], Ct);
        await _applier.Apply(message, Ct);
        await _applier.Flush(Ct);

        // Assert
        await _instances.Received(1).GetMetadataWithoutValues(
            Arg.Is<IReadOnlyCollection<string>>(ids => ids.SequenceEqual(new[] { AddressId })), Arg.Any<CancellationToken>());
        await _instances.DidNotReceive().GetMetadata(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _store.Received(1).WaitingFor(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>());
        _instances.Received(1).StageRelation(AddressId, BuildingId, AddressHasBuilding);
    }

    [Fact]
    public async Task Prepare_WhenNothingIsParked_ANodeDoesNotLookForRelationsWaitingForIt()
    {
        // Arrange
        GivenStored();
        var message = Node(State(version: 1));

        // Act
        await _applier.Prepare([message], Ct);
        await _applier.Apply(message, Ct);

        // Assert
        await _store.DidNotReceiveWithAnyArgs().WaitingFor(default(IReadOnlyCollection<string>)!, default);
    }

    [Fact]
    public async Task Flush_TellsTheClientsOnce_PerUseCase_WithEveryCause()
    {
        // Arrange
        GivenStored();

        // Act
        await _applier.Apply(Node(State(version: 1)), Ct);
        await _applier.Apply(Node(State(version: 2) with { NodeId = AddressId, Classification = Address, CausedBy = "e-3" }), Ct);
        await _applier.Flush(Ct);

        // Assert
        _notifier.Received(1).NotifyChanged(UseCase, ChangedIds.Are(BuildingId, AddressId), ChangedIds.Are(), ChangedIds.Are("e-1", "e-3"));
        _notifier.ReceivedCalls().Count().ShouldBe(1);
    }

    [Fact]
    public async Task Discard_DropsWhatWasToBeAnnounced()
    {
        // Act
        await _applier.Apply(Node(State(version: 1)), Ct);
        _applier.Discard();
        await _applier.Flush(Ct);

        // Assert
        _notifier.ReceivedCalls().ShouldBeEmpty();
    }

    // ── helpers ───────────────────────────────────────────────────────────────

    /// <summary>What the bulk reads of <see cref="GraphEventApplier.Prepare"/> find and what the single reads find.</summary>
    private void GivenStored(params InstanceMetaData[] stored)
    {
        _instances.GetMetadata(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<string, InstanceMetaData>>(stored.ToDictionary(m => m.Id)));
        _instances.GetMetadataWithoutValues(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<string, InstanceMetaData>>(stored.ToDictionary(m => m.Id, m => new InstanceMetaData
            {
                Id = m.Id,
                Name = m.Name,
                ClassificationId = m.ClassificationId,
                Version = m.Version,
                Status = m.Status,
            })));
        foreach (var metadata in stored)
            _instances.GetMetadata(metadata.Id, Arg.Any<CancellationToken>()).Returns(metadata);
    }

    /// <summary>These relations are parked, so the batch has to look for and release parked relations.</summary>
    private void GivenParked(params PendingRelation[] parked)
    {
        _store.AnyParked(Arg.Any<CancellationToken>()).Returns(true);
        _store.WaitingFor(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<PendingRelation>>(parked
                .Where(p => call.ArgAt<IReadOnlyCollection<string>>(0).Contains(p.SubjectId) || call.ArgAt<IReadOnlyCollection<string>>(0).Contains(p.ObjectId))
                .ToList()));
    }

    /// <summary>Matches parks of exactly these relations.</summary>
    private static IReadOnlyCollection<PendingRelation> ParksAre(params (string S, string P, string O)[] relations)
    {
        var expected = relations.Select(r => $"{r.S} {r.P} {r.O}").Order().ToList();
        return Arg.Is<IReadOnlyCollection<PendingRelation>>(parks =>
            parks.Select(p => p.SubjectId + " " + p.PropertyUri + " " + p.ObjectId).Order().SequenceEqual(expected)
            && parks.All(p => p.UseCaseId == UseCase));
    }

    /// <summary>Matches exactly these relations.</summary>
    private static IReadOnlyCollection<(string, string, string)> TriplesAre(params (string S, string P, string O)[] relations)
    {
        var expected = relations.Select(r => $"{r.S} {r.P} {r.O}").Order().ToList();
        return Arg.Is<IReadOnlyCollection<(string, string, string)>>(released =>
            released.Select(r => r.Item1 + " " + r.Item2 + " " + r.Item3).Order().SequenceEqual(expected));
    }

    private static NodeState State(long version, Dictionary<string, string?>? values = null) => new()
    {
        NodeId = BuildingId,
        Classification = Building,
        Version = version,
        Status = NodeStatus.Active,
        Values = values ?? new Dictionary<string, string?> { [BuildingName] = "RIVERSIDE" },
        CausedBy = "e-1",
    };

    /// <summary>The use cases holding a node before the batch, in generation 0.</summary>
    private void GivenHeld(string id, params Guid[] useCases) => _members[id] = useCases.ToDictionary(useCase => useCase, _ => 0L);

    /// <summary>The use cases holding a relation before the batch, in <paramref name="generation"/>.</summary>
    private void GivenRelationHeld(string subjectId, string predicateUri, string objectId, params Guid[] useCases) =>
        GivenRelationHeldIn(0, subjectId, predicateUri, objectId, useCases);

    private void GivenRelationHeldIn(long generation, string subjectId, string predicateUri, string objectId, params Guid[] useCases) =>
        _relationMembers.AddRange(useCases.Select(useCase => new RelationMembership
        {
            UseCaseId = useCase, SubjectId = subjectId, PredicateUri = predicateUri, ObjectId = objectId, Generation = generation,
        }));

    private static GraphStateMessage Node(NodeState state, Guid? useCase = null) =>
        new(Key(GraphKeys.Node(state.NodeId)), useCase ?? UseCase, state);

    private static GraphStateMessage Relation(Guid? useCase = null) =>
        new(Key(GraphKeys.Relation(AddressId, AddressHasBuilding, BuildingId)), useCase ?? UseCase, new RelationState
        {
            Subject = AddressId,
            Predicate = AddressHasBuilding,
            Object = BuildingId,
            Version = 2,
            CausedBy = "e-2",
        });

    private static BatchApplied Batch() => new()
    {
        BatchId = "upload-42", App = "excelimport", Source = "excelimport/excel-1", Nodes = 12, Relations = 3, Conflicts = 1,
    };

    private static GraphKey Key(string key) => GraphKeys.TryParse(key, out var parsed) ? parsed : throw new ArgumentException(key);

    private static InstanceMetaData Stored(
        string id, string classificationId, string name, long version = 1, string status = InstanceStatus.Active,
        Dictionary<string, string>? values = null) => new()
    {
        Id = id,
        Name = name,
        ClassificationId = classificationId,
        Properties = values ?? [],
        Version = version,
        Status = status,
    };

    private static PendingRelation Parked(string subjectId, string propertyUri, string objectId) => new()
    {
        SubjectId = subjectId,
        PropertyUri = propertyUri,
        ObjectId = objectId,
        UseCaseId = UseCase,
    };
}
