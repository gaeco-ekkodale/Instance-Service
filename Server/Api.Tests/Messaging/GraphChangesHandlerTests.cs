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
using Gaeco.Instance.Api.Messaging.Consumers;
using Gaeco.Instance.Api.Services;
using Gaeco.Instance.Domain.Repositories;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Shouldly;
using System.Text;

namespace Gaeco.Instance.Api.Tests.Messaging;

/// <summary>
/// A batch from the state topics: read by its event types and keys, applied in order, written
/// together, and stopped at the first message that fails.
/// </summary>
public class GraphChangesHandlerTests
{
    private static readonly Guid UseCase = Guid.Parse("6f1c0000-0000-0000-0000-00000000000a");
    private static readonly string Topic = GraphTopics.Current(UseCase);

    private readonly IGraphEventApplier _applier = Substitute.For<IGraphEventApplier>();
    private readonly IDeletedUseCaseStore _deletedUseCases = Substitute.For<IDeletedUseCaseStore>();
    private readonly GraphChangesHandler _handler;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly IReadOnlyDictionary<Guid, UseCaseReading> Readings = new Dictionary<Guid, UseCaseReading> { [UseCase] = new(3, Rebuilding: true) };

    public GraphChangesHandlerTests()
    {
        _applier.Apply(Arg.Any<GraphStateMessage>(), Arg.Any<CancellationToken>()).Returns(GraphEventOutcome.Applied());
        _deletedUseCases.Deleted(Arg.Any<CancellationToken>()).Returns(new HashSet<Guid>());
        _handler = new GraphChangesHandler(NullLogger<GraphChangesHandler>.Instance, _applier, _deletedUseCases);
    }

    [Fact]
    public async Task When_EveryMessageApplies_Then_TheyAreAppliedInOrder_WithTheirKeysBodiesUseCaseAndReading()
    {
        // Arrange
        var batch = new[] { Message(0, "n1"), Message(1, "n2"), Message(2, "n3") };

        // Act
        var result = await _handler.Handle(batch, Readings, Ct);

        // Assert
        result.ShouldBe(new BatchResult(3));
        Received.InOrder(() =>
        {
            _applier.Apply(Arg.Is<GraphStateMessage>(m =>
                m.Key.Parts[0] == "n1" && m.UseCase == UseCase && ((NodeState)m.State!).CausedBy == "batch-1" && m.Time != null
                && m.Generation == 3 && m.Rebuilding), Arg.Any<CancellationToken>());
            _applier.Apply(Arg.Is<GraphStateMessage>(m => m.Key.Parts[0] == "n2"), Arg.Any<CancellationToken>());
            _applier.Apply(Arg.Is<GraphStateMessage>(m => m.Key.Parts[0] == "n3"), Arg.Any<CancellationToken>());
            _applier.Flush(Arg.Any<CancellationToken>());
        });
        await _applier.Received(1).Flush(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task When_TheUseCaseOfTheTopicIsDeleted_Then_ItsStatesArePassedOver_ButItsTombstonesApplied()
    {
        // Arrange: a state arriving after the use case was cleaned up would hold its node for no one.
        _deletedUseCases.Deleted(Arg.Any<CancellationToken>()).Returns(new HashSet<Guid> { UseCase });
        var batch = new[]
        {
            Message(0, "n1"),
            new ConsumedMessage(Topic, 0, 1, null, new Dictionary<string, string>(), GraphKeys.Node("n2")),
        };

        // Act
        var result = await _handler.Handle(batch, Readings, Ct);

        // Assert
        result.ShouldBe(new BatchResult(2));
        await _applier.Received(1).Apply(Arg.Any<GraphStateMessage>(), Arg.Any<CancellationToken>());
        await _applier.Received(1).Apply(Arg.Is<GraphStateMessage>(m => m.Key.Parts[0] == "n2" && m.State == null), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task When_ATombstoneComesWithoutHeaders_Then_ItIsAppliedByItsKey_InTheUseCaseOfTheTopic()
    {
        // Act
        var result = await _handler.Handle([new ConsumedMessage(Topic, 0, 0, null, new Dictionary<string, string>(), GraphKeys.Node("n1"))], Readings, Ct);

        // Assert
        result.ShouldBe(new BatchResult(1));
        await _applier.Received(1).Apply(
            Arg.Is<GraphStateMessage>(m => m.Key.Kind == GraphKeys.NodeKind && m.State == null && m.UseCase == UseCase), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task When_ARelationTombstoneArrives_Then_ItsIdsAreTakenFromTheKey()
    {
        // Arrange
        var key = GraphKeys.Relation("b1", "https://x.org/o#hasStorey", "s1");

        // Act
        await _handler.Handle([new ConsumedMessage(Topic, 0, 0, null, Headers(GraphEventTypes.RelationDeleted, tombstone: true), key)], Readings, Ct);

        // Assert
        await _applier.Received(1).Apply(Arg.Is<GraphStateMessage>(m =>
            m.State == null && m.Key.Kind == GraphKeys.RelationKind
            && m.Key.Parts.SequenceEqual(new[] { "b1", "https://x.org/o#hasStorey", "s1" })), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task When_AMessageHasAnUnknownTypeKeyOrBody_OrABodyThatDoesNotFitItsKey_Then_ItIsPassedOver()
    {
        // Arrange
        var unknownType = Message(0, "n1") with { Headers = Headers("NodeUpsertedV4") };
        var noType = Message(1, "n1") with { Headers = new Dictionary<string, string>() };
        var unknownKey = Message(2, "n2") with { Key = "n2" };
        var unreadable = Message(3, "n2") with { Value = Encoding.UTF8.GetBytes("{not json") };
        var wrongKey = Message(4, "n2") with { Key = GraphKeys.Batch("n2") };
        var otherNode = Message(5, "n2") with { Key = GraphKeys.Node("n4") };
        var noKey = Message(6, "n2") with { Key = null };
        var nullBody = Message(7, "n2") with { Value = "null"u8.ToArray() };
        var noClassification = Message(8, "n2") with { Value = Encoding.UTF8.GetBytes("""{"nodeId":"n2","version":1,"status":"Active","causedBy":"b"}""") };

        // Act
        var result = await _handler.Handle(
            [unknownType, noType, unknownKey, unreadable, wrongKey, otherNode, noKey, nullBody, noClassification, Message(9, "n3")], Readings, Ct);

        // Assert: each is skipped on its own, the batch goes on.
        result.ShouldBe(new BatchResult(10));
        await _applier.Received(1).Apply(Arg.Any<GraphStateMessage>(), Arg.Any<CancellationToken>());
        await _applier.Received(1).Apply(Arg.Is<GraphStateMessage>(m => m.Key.Parts[0] == "n3"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task When_ABodyLacksItsId_Then_TheIdComesFromTheKey()
    {
        // Arrange
        var withoutId = Message(0, "n1") with { Value = Encoding.UTF8.GetBytes("""{"classification":"Building","version":1,"status":"Active","causedBy":"b"}""") };

        // Act
        var result = await _handler.Handle([withoutId], Readings, Ct);

        // Assert
        result.ShouldBe(new BatchResult(1));
        await _applier.Received(1).Apply(Arg.Is<GraphStateMessage>(m => m.Key.Parts[0] == "n1" && ((NodeState)m.State!).NodeId == "n1"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task When_TheApplierRejects_Then_TheMessageIsPassedOverAndTheBatchGoesOn()
    {
        // Arrange
        _applier.Apply(Arg.Is<GraphStateMessage>(m => m.Key.Parts[0] == "n1"), Arg.Any<CancellationToken>())
            .Returns(GraphEventOutcome.Rejected("Node n1 was sent without a classification."));

        // Act
        var result = await _handler.Handle([Message(0, "n1"), Message(1, "n2")], Readings, Ct);

        // Assert
        result.ShouldBe(new BatchResult(2));
        await _applier.Received(1).Apply(Arg.Is<GraphStateMessage>(m => m.Key.Parts[0] == "n2"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task When_AMessageFails_Then_TheMessagesBeforeItAreDoneAndTheRestIsLeft()
    {
        // Arrange: the failure repeats when the batch is applied one by one.
        var broken = new InvalidOperationException("ArcadeDB closed the connection.");
        _applier.Apply(Arg.Is<GraphStateMessage>(m => m.Key.Parts[0] == "n2"), Arg.Any<CancellationToken>()).ThrowsAsync(broken);

        // Act
        var result = await _handler.Handle([Message(0, "n1"), Message(1, "n2"), Message(2, "n3")], Readings, Ct);

        // Assert
        result.ShouldBe(new BatchResult(1, broken));
        await _applier.DidNotReceive().Apply(Arg.Is<GraphStateMessage>(m => m.Key.Parts[0] == "n3"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task When_WritingTheBatchAtOnceFails_Then_ItIsAppliedAgainOneByOne()
    {
        // Arrange
        _applier.Flush(Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("ArcadeDB closed the connection.")), Task.CompletedTask);

        // Act
        var result = await _handler.Handle([Message(0, "n1"), Message(1, "n2"), Message(2, "n3")], Readings, Ct);

        // Assert
        result.ShouldBe(new BatchResult(3));
        _applier.Received(1).Discard();
        await _applier.Received(2).Prepare(Arg.Any<IReadOnlyCollection<GraphStateMessage>>(), Arg.Any<CancellationToken>());
        await _applier.Received(2).Apply(Arg.Is<GraphStateMessage>(m => m.Key.Parts[0] == "n1"), Arg.Any<CancellationToken>());
        await _applier.Received(4).Flush(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task When_WritingAMessageFails_Then_OnlyTheMessagesBeforeItAreDone()
    {
        // Arrange: at once, then n1 alone, then n2 alone, which fails again.
        var broken = new InvalidOperationException("Value too long.");
        _applier.Flush(Arg.Any<CancellationToken>())
            .Returns(Task.FromException(broken), Task.CompletedTask, Task.FromException(broken));

        // Act
        var result = await _handler.Handle([Message(0, "n1"), Message(1, "n2"), Message(2, "n3")], Readings, Ct);

        // Assert
        result.ShouldBe(new BatchResult(1, broken));
    }

    private static ConsumedMessage Message(long offset, string nodeId)
    {
        var state = new NodeState
        {
            NodeId = nodeId, Classification = "Building", Version = 1, Status = NodeStatus.Active, CausedBy = "batch-1",
        };

        return new ConsumedMessage(Topic, 0, offset, GraphJson.SerializeToUtf8Bytes(state), Headers(GraphEventTypes.NodeUpserted), GraphKeys.Node(nodeId));
    }

    /// <summary>The CloudEvents headers the router writes.</summary>
    private static Dictionary<string, string> Headers(string eventType, bool tombstone = false) =>
        GraphHeaders.Create(eventType, "core-event-router", tombstone: tombstone).ToDictionary();
}
