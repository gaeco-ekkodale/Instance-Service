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
using Gaeco.Instance.Api.Options;
using Gaeco.Instance.Api.Services;
using Gaeco.Instance.Api.Tests.TestData;
using Gaeco.Instance.Api.Utilities;
using Gaeco.Instance.Api.Utilities.Provider;
using Gaeco.Instance.Infrastructure.Exceptions;
using Gaeco.Instance.Domain.Repositories;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Enums;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Shouldly;
using static Gaeco.Instance.Api.Tests.TestData.RecordingOutbox;

namespace Gaeco.Instance.Api.Tests.Services;

/// <summary>
/// Creating, updating, deleting and restoring instances: what is checked, and which v3 events go
/// to the outbox with which headers. Nothing is written to the graph directly.
/// </summary>
public class InstanceManagementServiceTests
{
    private static readonly Guid UseCaseId = Guid.Parse("0e5ac0de-0000-4000-8000-000000000001");
    private const string ClassificationId = "class-a";
    private const string NameId = "https://example.org/class-a/Name";
    private const string HeightId = "https://example.org/class-a/Height";

    private readonly IInstanceRepository _repository = Substitute.For<IInstanceRepository>();
    private readonly IClassificationService _classifications = Substitute.For<IClassificationService>();
    private readonly IAccessRightsProvider _accessRightsProvider = Substitute.For<IAccessRightsProvider>();
    private readonly IUserGroupProvider _userGroupProvider = Substitute.For<IUserGroupProvider>();
    private readonly IAccessRightHelper _accessRightHelper = Substitute.For<IAccessRightHelper>();
    private readonly GraphChangeWriter _writer;
    private readonly RecordingOutbox _outbox;

    public InstanceManagementServiceTests()
    {
        _accessRightsProvider.ReturnsRights([]);
        _userGroupProvider.GetUserGroupIdsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns([]);

        // The use case holds every instance.
        _repository.HeldBy(UseCaseId, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlySet<string>>(call.Arg<IReadOnlyCollection<string>>().ToHashSet()));
        _classifications.GetClassificationAsync(UseCaseId, ClassificationId, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new Classification
            {
                Id = ClassificationId,
                PropertySets = [new PropertySet { Properties = [new Property { Id = NameId, Name = "Name" }, new Property { Id = HeightId, Name = "Height" }] }],
            });
        AllowCreating(true);
        AllowRelating(true);
        AllowUpdating(true);
        AllowWriting(true);
        AllowDeleting(true);
        (_writer, _outbox) = Writer();
    }

    [Fact]
    public async Task When_AnInstanceIsCreatedWithARelation_Then_TheNodeAndTheRelationAreUpserted_AsOneChangeBatch()
    {
        // Arrange: the other node is the subject, so the relation is based on its stored version.
        _repository.GetMetadata("other", Arg.Any<CancellationToken>()).Returns(new InstanceMetaData { Id = "other", ClassificationId = "class-b", Version = 7 });

        // Act
        var result = await Service().CreateAsync(UseCaseId, new CreateInstanceCommand
        {
            Name = "RIVERSIDE",
            ClassificationId = ClassificationId,
            Properties = new Dictionary<string, string> { ["height"] = "12", ["unknown"] = "x" },
            Relation = new CreateInstanceCommand.CreateInstanceWithRelation { PredicateUri = "p", InstanceId = "other", Direction = Direction.From },
        }, Token());

        // Assert
        _outbox.Saves.ShouldBe(1);
        var batch = _outbox.Messages.ShouldHaveSingleItem();
        batch.Events.Count.ShouldBe(2);
        result.EventIds.ShouldBe([batch.BatchId!.Value.ToString("D")]);

        var node = _outbox.Saved[0];
        EventType(node).ShouldBe(GraphEventTypes.NodeUpserted);
        // A new node is created by saying it exists: without a version to base on.
        BasedOn(node).ShouldBeNull();
        var upserted = Body<NodeUpserted>(node);
        upserted.NodeId.ShouldBe(result.Id);
        upserted.Source.ShouldBeNull();
        upserted.Actor.ShouldBe("user-1");
        upserted.Classification.ShouldBe(ClassificationId);
        upserted.Values.ShouldBe(new Dictionary<string, string?> { [HeightId] = "12", [NameId] = "RIVERSIDE" }, ignoreOrder: true);

        var relation = _outbox.Saved[1];
        EventType(relation).ShouldBe(GraphEventTypes.RelationUpserted);
        BasedOn(relation).ShouldBe(7);
        Body<RelationUpserted>(relation).ShouldSatisfyAllConditions(
            body => body.Subject.ShouldBe("other"),
            body => body.Predicate.ShouldBe("p"),
            body => body.Object.ShouldBe(result.Id));

        _repository.ReceivedCalls().Where(call => call.GetMethodInfo().Name.StartsWith("Create") || call.GetMethodInfo().Name.StartsWith("Stage"))
            .ShouldBeEmpty();
    }

    [Fact]
    public async Task When_AChangeIsRecorded_Then_ItIsASingleChange_WhoseBodyCarriesTheUseCaseAndTheActor_ButNoSource()
    {
        // Act
        var result = await Service().CreateAsync(UseCaseId, new CreateInstanceCommand { Name = "RIVERSIDE", ClassificationId = ClassificationId }, Token());

        // Assert
        var message = _outbox.Messages.ShouldHaveSingleItem();
        message.BatchId.ShouldBeNull();
        var saved = message.Events.ShouldHaveSingleItem();
        result.EventIds.ShouldBe([saved.Id]);
        var body = Body(saved);
        body.UseCaseId.ShouldBe(UseCaseId);
        body.Source.ShouldBeNull();
        body.Actor.ShouldBe("user-1");
    }

    [Fact]
    public async Task When_TheCallerMayNotRelateToTheOtherEnd_Then_NothingIsRecorded()
    {
        // Arrange
        AllowRelating(false);
        _repository.GetMetadata("hidden", Arg.Any<CancellationToken>()).Returns(new InstanceMetaData { Id = "hidden", ClassificationId = "class-secret" });

        // Act
        var act = () => Service().CreateAsync(UseCaseId, WithRelationTo("hidden"), Token());

        // Assert
        await act.ShouldThrowAsync<UnauthorizedAccessException>();
        _outbox.Saved.ShouldBeEmpty();
    }

    [Fact]
    public async Task When_TheOtherEndDoesNotExist_Then_NothingIsRecorded()
    {
        // Arrange
        _repository.GetMetadata("missing", Arg.Any<CancellationToken>()).Returns((InstanceMetaData?)null);

        // Act
        var act = () => Service().CreateAsync(UseCaseId, WithRelationTo("missing"), Token());

        // Assert
        await act.ShouldThrowAsync<NotFoundException>();
        _outbox.Saved.ShouldBeEmpty();
    }

    [Fact]
    public async Task When_TheCallerMayNotCreate_Then_NothingIsRecorded()
    {
        // Arrange
        AllowCreating(false);

        // Act
        var act = () => Service().CreateAsync(UseCaseId, new CreateInstanceCommand { Name = "x", ClassificationId = ClassificationId }, Token());

        // Assert
        await act.ShouldThrowAsync<UnauthorizedAccessException>();
        _outbox.Saved.ShouldBeEmpty();
    }

    [Fact]
    public async Task When_AnInstanceIsUpdated_Then_TheChangedValuesAreSentBasedOnTheLoadedVersion()
    {
        // Act
        var result = await Service().UpdateAsync(UseCaseId, new UpdateInstanceCommand
        {
            Instance = Stored(version: 9),
            Name = "renamed",
            Properties = new Dictionary<string, string> { ["height"] = "12", ["unknown"] = "x" },
            BasedOn = 5,
        }, Token());

        // Assert
        var message = _outbox.Saved.ShouldHaveSingleItem();
        result.EventIds.ShouldBe([message.Id]);
        EventType(message).ShouldBe(GraphEventTypes.NodeUpserted);
        BasedOn(message).ShouldBe(5);
        var upserted = Body<NodeUpserted>(message);
        upserted.NodeId.ShouldBe("i1");
        upserted.Classification.ShouldBe(ClassificationId);
        upserted.Values.ShouldBe(new Dictionary<string, string?> { [HeightId] = "12", [NameId] = "renamed" }, ignoreOrder: true);
        upserted.Status.ShouldBeNull();
    }

    [Fact]
    public async Task When_AnUpdateNamesNoVersion_Then_ItIsBasedOnTheStoredOne_AndAnEmptyValueIsExplicitlyEmpty()
    {
        // Act
        await Service().UpdateAsync(UseCaseId, new UpdateInstanceCommand
        {
            Instance = Stored(version: 9),
            Properties = new Dictionary<string, string> { [HeightId] = "" },
        }, Token());

        // Assert
        var message = _outbox.Saved.ShouldHaveSingleItem();
        BasedOn(message).ShouldBe(9);
        var upserted = Body<NodeUpserted>(message);
        upserted.Values.ShouldBe(new Dictionary<string, string?> { [HeightId] = null });
    }

    [Fact]
    public async Task When_NothingChanged_Then_NothingIsSent()
    {
        // Act: the name is the stored one.
        var result = await Service().UpdateAsync(UseCaseId, new UpdateInstanceCommand { Instance = Stored(version: 4), Name = "RIVERSIDE" }, Token());

        // Assert
        result.ShouldBe(GraphWriteResult.Unchanged);
        _outbox.Saved.ShouldBeEmpty();
    }

    [Fact]
    public async Task When_TheCallerHasNoWriteRight_Then_NotEvenARenameIsWritten()
    {
        // Arrange
        AllowWriting(false);

        // Act
        var act = () => Service().UpdateAsync(UseCaseId, new UpdateInstanceCommand { Instance = Stored(version: 4), Name = "renamed" }, Token());

        // Assert
        await act.ShouldThrowAsync<UnauthorizedAccessException>();
        _outbox.Saved.ShouldBeEmpty();
    }

    [Fact]
    public async Task When_NoGivenValueMayBeWritten_Then_TheUpdateIsRefused()
    {
        // Arrange
        AllowUpdating(false);

        // Act
        var act = () => Service().UpdateAsync(UseCaseId, new UpdateInstanceCommand
        {
            Instance = Stored(version: 1),
            Properties = new Dictionary<string, string> { ["Height"] = "12" },
        }, Token());

        // Assert
        await act.ShouldThrowAsync<UnauthorizedAccessException>();
        _outbox.Saved.ShouldBeEmpty();
    }

    [Fact]
    public async Task When_AnInstanceIsDeleted_Then_NodeDeletedIsSent_WithoutAVersion_AndNoArchiveIsSent()
    {
        // Act
        var result = await Service().DeleteAsync(UseCaseId, InstanceWith(new Dto.MetadataProperty { IsReadOnly = true, Value = "" }), Token());

        // Assert
        var message = _outbox.Saved.ShouldHaveSingleItem();
        EventType(message).ShouldBe(GraphEventTypes.NodeDeleted);
        result.EventIds.ShouldBe([message.Id]);
        BasedOn(message).ShouldBeNull();
        var deleted = Body<NodeDeleted>(message);
        deleted.NodeId.ShouldBe("i1");
        deleted.UseCaseId.ShouldBe(UseCaseId);
        deleted.Actor.ShouldBe("user-1");
        deleted.Source.ShouldBeNull();
        result.OtherSources.ShouldBeEmpty();
    }

    [Fact]
    public async Task When_AnInstanceIsDeleted_Then_TheOtherSourcesOfItsValuesAreNamed_ButNotThisService()
    {
        // Arrange: a value set here, one by an import, and one by this service under a sub-source.
        var instance = InstanceWith();
        instance.Metadata.Sources = new Dictionary<string, string>
        {
            [NameId] = "core-instance",
            [HeightId] = "app-excel-importer/Rooms.xlsx",
            ["https://example.org/class-a/Width"] = "core-instance/sub",
        };

        // Act
        var result = await Service().DeleteAsync(UseCaseId, instance, Token());

        // Assert
        var (instanceId, sources) = result.OtherSources.ShouldHaveSingleItem();
        instanceId.ShouldBe("i1");
        sources.ShouldBe(["app-excel-importer/Rooms.xlsx"]);
        EventType(_outbox.Saved.ShouldHaveSingleItem()).ShouldBe(GraphEventTypes.NodeDeleted);
    }

    [Fact]
    public async Task When_AReadOnlyPropertyHasAValue_Then_TheInstanceIsNotDeleted()
    {
        // Act
        var act = () => Service().DeleteAsync(UseCaseId, InstanceWith(new Dto.MetadataProperty { IsReadOnly = true, Value = "kept" }), Token());

        // Assert
        await act.ShouldThrowAsync<UnauthorizedAccessException>();
        _outbox.Saved.ShouldBeEmpty();
    }

    [Fact]
    public async Task When_TheCallerMayNotDelete_Then_TheInstanceIsNeitherDeletedNorRestored()
    {
        // Arrange
        AllowDeleting(false);

        // Act
        var delete = () => Service().DeleteAsync(UseCaseId, InstanceWith(), Token());
        var restore = () => Service().RestoreAsync(UseCaseId, InstanceWith(), null, Token());

        // Assert
        await delete.ShouldThrowAsync<UnauthorizedAccessException>();
        await restore.ShouldThrowAsync<UnauthorizedAccessException>();
        _outbox.Saved.ShouldBeEmpty();
    }

    [Fact]
    public async Task When_AnInstanceIsRestored_Then_StatusActiveIsSentWithoutValues_BasedOnTheStoredVersion()
    {
        // Act
        await Service().RestoreAsync(UseCaseId, InstanceWith(), basedOn: null, Token());

        // Assert
        var message = _outbox.Saved.ShouldHaveSingleItem();
        EventType(message).ShouldBe(GraphEventTypes.NodeUpserted);
        BasedOn(message).ShouldBe(2);
        var upserted = Body<NodeUpserted>(message);
        upserted.NodeId.ShouldBe("i1");
        upserted.Classification.ShouldBe(ClassificationId);
        upserted.Status.ShouldBe(NodeStatus.Active);
        upserted.Values.ShouldBeNull();
    }

    [Fact]
    public async Task When_SeveralInstancesAreDeleted_Then_TheyAreOneChangeBatch_AnsweredWithItsBatchId()
    {
        // Act
        var result = await Service().DeleteAllAsync(UseCaseId, [InstanceWith(), InstanceWith("i2")], Token());

        // Assert
        var batch = _outbox.Messages.ShouldHaveSingleItem();
        batch.BatchId.ShouldNotBeNull();
        result.EventIds.ShouldBe([batch.BatchId!.Value.ToString("D")]);
        batch.Events.Select(e => (EventType(e), Body<NodeDeleted>(e).NodeId)).ShouldBe(
            [(GraphEventTypes.NodeDeleted, "i1"), (GraphEventTypes.NodeDeleted, "i2")]);
    }

    [Fact]
    public async Task When_OneOfSeveralInstancesMayNotBeDeleted_Then_NoneIs()
    {
        // Act
        var act = () => Service().DeleteAllAsync(UseCaseId,
            [InstanceWith(), InstanceWith("i2", new Dto.MetadataProperty { IsReadOnly = true, Value = "kept" })],
            Token());

        // Assert
        await act.ShouldThrowAsync<UnauthorizedAccessException>();
        _outbox.Saves.ShouldBe(0);
    }

    [Fact]
    public async Task When_SeveralInstancesAreUpdated_Then_TheChangedOnesAreOneChangeBatch()
    {
        // Act: the second one changes nothing.
        var result = await Service().UpdateAllAsync(UseCaseId,
        [
            new UpdateInstanceCommand { Instance = Stored(version: 3), Properties = new Dictionary<string, string> { ["height"] = "12" } },
            new UpdateInstanceCommand { Instance = Stored(version: 1, id: "i2"), Name = "RIVERSIDE" },
            new UpdateInstanceCommand { Instance = Stored(version: 5, id: "i3"), Name = "renamed" },
        ], Token());

        // Assert
        var batch = _outbox.Messages.ShouldHaveSingleItem();
        result.EventIds.ShouldBe([batch.BatchId!.Value.ToString("D")]);
        batch.Events.Select(e => (Body<NodeUpserted>(e).NodeId, BasedOn(e))).ShouldBe([("i1", (long?)3), ("i3", (long?)5)]);
    }

    private void AllowCreating(bool allowed) =>
        _accessRightHelper.CanCreate(Arg.Any<string>(), Arg.Any<List<string>>(), Arg.Any<IEnumerable<AccessRight>>(), Arg.Any<Guid>()).Returns(allowed);

    private void AllowRelating(bool allowed) =>
        _accessRightHelper.CanCreateRelations(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<List<string>>(), Arg.Any<IEnumerable<AccessRight>>(), Arg.Any<Guid>()).Returns(allowed);

    private void AllowWriting(bool allowed) =>
        _accessRightHelper.HasWrite(Arg.Any<string>(), Arg.Any<List<string>>(), Arg.Any<IEnumerable<AccessRight>>(), Arg.Any<Guid>()).Returns(allowed);

    private static CreateInstanceCommand WithRelationTo(string otherId) => new()
    {
        Name = "x",
        ClassificationId = ClassificationId,
        Relation = new CreateInstanceCommand.CreateInstanceWithRelation { PredicateUri = "p", InstanceId = otherId }
    };

    private void AllowUpdating(bool allowed) =>
        _accessRightHelper.CanUpdate(Arg.Any<string>(), Arg.Any<List<string>>(), Arg.Any<IEnumerable<AccessRight>>(), Arg.Any<Guid>(), Arg.Any<string>()).Returns(allowed);

    private void AllowDeleting(bool allowed) =>
        _accessRightHelper.CanDelete(Arg.Any<string>(), Arg.Any<List<string>>(), Arg.Any<IEnumerable<AccessRight>>(), Arg.Any<Guid>()).Returns(allowed);

    private static InstanceMetaData Stored(long version, string id = "i1") =>
        new() { Id = id, Name = "RIVERSIDE", ClassificationId = ClassificationId, Version = version };

    private static InstanceMetadataResult InstanceWith(params Dto.MetadataProperty[] properties) => InstanceWith("i1", properties);

    private static InstanceMetadataResult InstanceWith(string id, params Dto.MetadataProperty[] properties) => new()
    {
        Metadata = new InstanceMetaData { Id = id, ClassificationId = ClassificationId, Version = 2 },
        MetadataProperties = properties,
    };

    private InstanceManagementService Service() => new(
        Substitute.For<ILogger<InstanceManagementService>>(),
        _repository,
        _classifications,
        _accessRightsProvider,
        _userGroupProvider,
        _accessRightHelper,
        _writer,
        Microsoft.Extensions.Options.Options.Create(new KafkaOptions { ClientId = "core-instance" }));
}
