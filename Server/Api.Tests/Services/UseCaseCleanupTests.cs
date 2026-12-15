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
using Gaeco.UseCase.Projection;
using Gaeco.Instance.Api.Messaging;
using Gaeco.Instance.Api.Services;
using Gaeco.Instance.Api.Utilities.Interfaces;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Gaeco.Instance.Api.Tests.Services;

/// <summary>
/// A deleted use case is recorded with the projection and reported to the state topic reader, and its
/// instances and relations are taken out in steps, each announced, until none is left; what no other
/// use case holds is deleted.
/// </summary>
public class UseCaseCleanupTests
{
    private static readonly Guid UseCaseId = Guid.Parse("8f7c1a52-4b8e-4c55-9d0e-2a64f3c9b001");

    private readonly IInstanceRepository _instances = Substitute.For<IInstanceRepository>();
    private readonly IGraphEventStore _graphEventStore = Substitute.For<IGraphEventStore>();
    private readonly IDeletedUseCaseStore _deletedUseCases = Substitute.For<IDeletedUseCaseStore>();
    private readonly INodePositionStore _positions = Substitute.For<INodePositionStore>();
    private readonly IGraphChangeNotifier _graphChangeNotifier = Substitute.For<IGraphChangeNotifier>();
    private readonly StateTopicUseCases _useCases = new();
    private readonly UseCaseCleanup _cleanup;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly (string, string, string) Released = ("i-2", "p", "x");

    public UseCaseCleanupTests()
    {
        var services = new ServiceCollection();
        services.AddSingleton(_instances);
        services.AddSingleton(_graphEventStore);
        services.AddSingleton(_deletedUseCases);
        services.AddSingleton(_positions);

        var scopes = services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        _cleanup = new UseCaseCleanup(
            scopes, new UseCaseGraphRemoval(scopes, _graphChangeNotifier, NullLogger<UseCaseGraphRemoval>.Instance),
            NullLogger<UseCaseCleanup>.Instance);
    }

    [Fact]
    public async Task When_AUseCaseIsDeleted_Then_ItIsRecordedAndReportedToTheReader()
    {
        // Arrange
        var handler = new UseCaseCleanupHandler(_deletedUseCases, _useCases, NullLogger<UseCaseCleanupHandler>.Instance);

        // Act
        await handler.OnBatchAppliedAsync(new UseCaseChanges { DeletedUseCases = [new UseCaseDeletedChange { UseCaseId = UseCaseId }] }, Ct);

        // Assert
        await _deletedUseCases.Received(1).Add(UseCaseId, Ct);
        _useCases.TakeChanged().ShouldBe([(UseCaseId, true)]);
    }

    [Fact]
    public async Task When_AUseCaseExistsAgain_Then_ItIsNoLongerDeleted_AndTheReaderReadsIt()
    {
        // Arrange
        var handler = new UseCaseCleanupHandler(_deletedUseCases, _useCases, NullLogger<UseCaseCleanupHandler>.Instance);
        _useCases.Deleted(UseCaseId);

        // Act
        await handler.OnBatchAppliedAsync(new UseCaseChanges { UpsertedUseCases = [new UseCaseUpsertedChange { UseCaseId = UseCaseId, Name = "back" }] }, Ct);

        // Assert
        await _deletedUseCases.Received(1).Remove(UseCaseId, Ct);
        _useCases.TakeChanged().ShouldBe([(UseCaseId, false)]);
        _useCases.TakeAll().ShouldBe(new Dictionary<Guid, bool> { [UseCaseId] = false });
    }

    [Fact]
    public async Task When_TheUseCaseIsCleanedUp_Then_EveryStepIsTakenOutAndTheUseCaseMarkedCleanedWhenNoneIsLeft()
    {
        // Arrange: two steps of instances, one of them deleting what no other use case holds, then
        // one step of relations.
        _instances.DeleteInstancesOfUseCase(UseCaseId, null, UseCaseGraphRemoval.BatchSize, Arg.Any<CancellationToken>())
            .Returns(new UseCaseRemoval(["i-1", "i-2"], ["i-1"]), new UseCaseRemoval(["i-3"], []), UseCaseRemoval.None);
        _instances.DeleteRelationsOfUseCase(UseCaseId, null, UseCaseGraphRemoval.RelationBatchSize, Arg.Any<CancellationToken>())
            .Returns(new RelationRemoval(2, [Released]), new RelationRemoval(0, []));

        // Act
        await _cleanup.CleanUpAsync(UseCaseId, Ct);

        // Assert
        await _graphEventStore.Received(1).ReleaseTouching(
            Arg.Is<IEnumerable<string>>(ids => ids.SequenceEqual(new[] { "i-1" })), Arg.Any<CancellationToken>());
        await _graphEventStore.Received(1).Release(
            Arg.Is<IReadOnlyCollection<(string SubjectId, string PropertyUri, string ObjectId)>>(relations => relations.Single().Equals(Released)),
            Arg.Any<CancellationToken>());
        // Once per step that took anything out.
        _graphChangeNotifier.Received(3).NotifyChanged(UseCaseId);
        await _positions.Received(1).DeleteUseCase(UseCaseId, Arg.Any<CancellationToken>());
        await _deletedUseCases.Received(1).MarkCleaned(UseCaseId, Arg.Any<CancellationToken>());
        await _deletedUseCases.DidNotReceiveWithAnyArgs().Remove(default!, default);
    }

    [Fact]
    public async Task When_AStepFails_Then_TheUseCaseStaysToCleanUp()
    {
        // Arrange
        _instances.DeleteInstancesOfUseCase(UseCaseId, null, UseCaseGraphRemoval.BatchSize, Arg.Any<CancellationToken>())
            .Returns<UseCaseRemoval>(_ => throw new InvalidOperationException("graph unreachable"));

        // Act
        var act = () => _cleanup.CleanUpAsync(UseCaseId, Ct);

        // Assert
        await act.ShouldThrowAsync<InvalidOperationException>();
        await _deletedUseCases.DidNotReceiveWithAnyArgs().MarkCleaned(default!, default);
    }

}
