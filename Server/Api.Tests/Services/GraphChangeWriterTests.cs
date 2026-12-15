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
using Gaeco.Instance.Api.Services;
using Shouldly;
using static Gaeco.Instance.Api.Tests.TestData.RecordingOutbox;

namespace Gaeco.Instance.Api.Tests.Services;

/// <summary>
/// An edit goes to the outbox in one transaction, as one message: one change is a single change,
/// several are one change batch. It is answered at once with what the state will name as its cause.
/// </summary>
public class GraphChangeWriterTests
{
    private static readonly Guid UseCase = Guid.Parse("6f1c0000-0000-0000-0000-00000000000a");
    private static readonly GraphActor Actor = new("user-1");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task When_OneChangeIsSaved_Then_ItIsASingleChange_AnsweredWithItsEventId()
    {
        // Arrange
        var (writer, outbox) = Writer();

        // Act
        var eventId = writer.UpsertNode(UseCase, Actor, "b1", "Building",
            new Dictionary<string, string?> { ["Hoehe"] = "15", ["Farbe"] = null }, basedOn: 19);
        var result = await writer.SaveAsync(Ct);

        // Assert
        result.EventIds.ShouldBe([eventId]);
        var message = outbox.Messages.ShouldHaveSingleItem();
        message.BatchId.ShouldBeNull();
        var saved = message.Events.ShouldHaveSingleItem();
        saved.Id.ShouldBe(eventId);
        saved.Type.ShouldBe(GraphEventTypes.NodeUpserted);

        var body = Body<NodeUpserted>(saved);
        body.UseCaseId.ShouldBe(UseCase);
        body.Source.ShouldBeNull();
        body.Actor.ShouldBe("user-1");
        body.BatchId.ShouldBeNull();
        body.BasedOn.ShouldBe(19);
        body.NodeId.ShouldBe("b1");
        body.Classification.ShouldBe("Building");
        body.Values.ShouldBe(new Dictionary<string, string?> { ["Hoehe"] = "15", ["Farbe"] = null });
        body.Status.ShouldBeNull();

        // A cleared field goes as explicitly empty; the body is PascalCase and carries no event id.
        saved.Body.ShouldContain("\"Farbe\":null");
        saved.Body.ShouldContain("\"BasedOn\":19");
        saved.Body.ShouldNotContain("EventId");
    }

    [Fact]
    public async Task When_AnEditHasSeveralChanges_Then_TheyAreOneChangeBatch_InTheirOrder_AnsweredWithTheBatchId()
    {
        // Arrange
        var (writer, outbox) = Writer();

        // Act
        writer.UpsertNode(UseCase, Actor, "n1", "Building", values: null, basedOn: null);
        writer.UpsertRelation(UseCase, Actor, new GraphRelation("n1", "p", "n2"), basedOn: null);
        var result = await writer.SaveAsync(Ct);

        // Assert
        outbox.Saves.ShouldBe(1);
        var message = outbox.Messages.ShouldHaveSingleItem();
        message.BatchId.ShouldNotBeNull();
        result.EventIds.ShouldBe([message.BatchId.Value.ToString("D")]);
        message.Events.Select(EventType).ShouldBe([GraphEventTypes.NodeUpserted, GraphEventTypes.RelationUpserted]);
        message.Events.Select(saved => saved.Id).Distinct().Count().ShouldBe(2);
        Body<NodeUpserted>(message.Events[0]).Values.ShouldBeNull();
    }

    [Fact]
    public async Task Archiving_and_restoring_are_a_status_based_on_a_version()
    {
        // Arrange
        var (writer, outbox) = Writer();

        // Act
        writer.UpsertNode(UseCase, Actor, "n1", "Building", values: null, basedOn: 3, NodeStatus.Archived);
        await writer.SaveAsync(Ct);
        writer.UpsertNode(UseCase, Actor, "n1", "Building", values: null, basedOn: 4, NodeStatus.Active);
        await writer.SaveAsync(Ct);

        // Assert
        outbox.Messages.Select(message => message.BatchId).ShouldBe([null, null]);
        var (archived, restored) = (Body<NodeUpserted>(outbox.Saved[0]), Body<NodeUpserted>(outbox.Saved[1]));
        (archived.Status, archived.BasedOn, archived.Classification, archived.Values).ShouldBe((NodeStatus.Archived, 3L, "Building", null));
        (restored.Status, restored.BasedOn).ShouldBe((NodeStatus.Active, 4L));
    }

    [Fact]
    public async Task A_deleted_node_is_a_NodeDeleted_without_a_version()
    {
        // Arrange
        var (writer, outbox) = Writer();

        // Act
        var eventId = writer.DeleteNode(UseCase, Actor, "n1");
        var result = await writer.SaveAsync(Ct);

        // Assert
        result.EventIds.ShouldBe([eventId]);
        var saved = outbox.Saved.ShouldHaveSingleItem();
        saved.Type.ShouldBe(GraphEventTypes.NodeDeleted);
        Body<NodeDeleted>(saved).ShouldSatisfyAllConditions(
            node => node.NodeId.ShouldBe("n1"),
            node => node.UseCaseId.ShouldBe(UseCase),
            node => node.Actor.ShouldBe("user-1"),
            node => node.BasedOn.ShouldBeNull(),
            node => node.Source.ShouldBeNull());
    }

    [Fact]
    public async Task A_removed_relation_is_archived_for_everyone_based_on_the_version_of_its_subject()
    {
        // Arrange
        var (writer, outbox) = Writer();

        // Act
        writer.DeleteRelation(UseCase, Actor, new GraphRelation("n2", "p", "n1"), basedOn: 8);
        await writer.SaveAsync(Ct);

        // Assert
        outbox.Saved.Select(EventType).ShouldBe([GraphEventTypes.RelationUpserted]);
        Body<RelationUpserted>(outbox.Saved[0]).ShouldSatisfyAllConditions(
            relation => relation.Status.ShouldBe(NodeStatus.Archived),
            relation => relation.BasedOn.ShouldBe(8),
            relation => relation.Subject.ShouldBe("n2"),
            relation => relation.Predicate.ShouldBe("p"),
            relation => relation.Object.ShouldBe("n1"));
    }

    [Fact]
    public async Task When_NothingWasAdded_Then_NothingIsSaved()
    {
        // Arrange
        var (writer, outbox) = Writer();

        // Act
        var result = await writer.SaveAsync(Ct);

        // Assert
        result.ShouldBe(GraphWriteResult.Unchanged);
        outbox.Saves.ShouldBe(0);
    }
}
