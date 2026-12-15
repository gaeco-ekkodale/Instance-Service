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
using Gaeco.Instance.Api.Utilities.Interfaces;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Repositories;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Gaeco.Instance.Api.Tests.Services;

/// <summary>
/// An admin purges the instances of deactivated classifications through the usual deletion of a
/// classification's instances, without announcing them a second time.
/// </summary>
public class DeactivatedInstanceServiceTests
{
    private static readonly DateTimeOffset Since = new(2026, 11, 3, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid UseCaseA = Guid.Parse("6f1c0000-0000-0000-0000-00000000000a");
    private static readonly Guid UseCaseB = Guid.Parse("6f1c0000-0000-0000-0000-00000000000b");

    private readonly IInstanceRepository _instances = Substitute.For<IInstanceRepository>();
    private readonly IDeactivatedClassificationStore _deactivated = Substitute.For<IDeactivatedClassificationStore>();
    private readonly IGraphEventStore _graphEventStore = Substitute.For<IGraphEventStore>();
    private readonly IGraphChangeNotifier _graphChangeNotifier = Substitute.For<IGraphChangeNotifier>();
    private readonly DeactivatedInstanceService _service;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public DeactivatedInstanceServiceTests()
    {
        _deactivated.List(Arg.Any<CancellationToken>()).Returns(
        [
            new DeactivatedClassification { Identifier = "slab", Since = Since },
            new DeactivatedClassification { Identifier = "wall", Since = Since },
        ]);
        _deactivated.Deactivated(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlySet<string>>(
                call.Arg<IReadOnlyCollection<string>>().Where(id => id is "slab" or "wall").ToHashSet()));
        _instances.DeleteInstancesByClassificationIds(Arg.Any<IEnumerable<string>>()).Returns(
        [
            new DeletedInstance("w-1", UseCaseA),
            new DeletedInstance("w-2", UseCaseB),
        ]);

        _service = new DeactivatedInstanceService(
            _instances, _deactivated, _graphEventStore, _graphChangeNotifier,
            NullLogger<DeactivatedInstanceService>.Instance);
    }

    [Fact]
    public async Task The_deactivated_classifications_come_with_their_number_of_instances()
    {
        _instances.CountInstances(Arg.Any<Guid?>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, int> { ["wall"] = 2 });

        var listed = await _service.ListAsync(Ct);

        listed.ShouldBe([new DeactivatedClassificationSummary("slab", Since, 0), new DeactivatedClassificationSummary("wall", Since, 2)]);
    }

    [Fact]
    public async Task Purging_a_deactivated_classification_deletes_its_instances_without_announcing_them_again()
    {
        var purged = await _service.PurgeAsync("wall", Ct);

        purged.ShouldBe(new PurgeResult(1, 2));
        await _instances.Received(1).DeleteInstancesByClassificationIds(Arg.Is<IEnumerable<string>>(ids => ids.SequenceEqual(new[] { "wall" })));
        await _graphEventStore.Received(1).ReleaseTouching(
            Arg.Is<IEnumerable<string>>(ids => ids.SequenceEqual(new[] { "w-1", "w-2" })), Arg.Any<CancellationToken>());
        _graphChangeNotifier.Received(1).NotifyChanged(UseCaseA);
        _graphChangeNotifier.Received(1).NotifyChanged(UseCaseB);

        // It stays deactivated until a guideline defines it again.
        await _deactivated.DidNotReceiveWithAnyArgs().ReactivateDefined(Ct);
    }

    [Fact]
    public async Task A_classification_that_is_not_deactivated_is_not_purged()
    {
        var purged = await _service.PurgeAsync("door", Ct);

        purged.ShouldBeNull();
        await _instances.DidNotReceiveWithAnyArgs().DeleteInstancesByClassificationIds(default!);
    }

    [Fact]
    public async Task Purging_all_deletes_the_instances_of_every_deactivated_classification_in_one_go()
    {
        var purged = await _service.PurgeAllAsync(Ct);

        purged.ShouldBe(new PurgeResult(2, 2));
        await _instances.Received(1).DeleteInstancesByClassificationIds(Arg.Is<IEnumerable<string>>(ids => ids.SequenceEqual(new[] { "slab", "wall" })));
    }

    [Fact]
    public async Task Purging_all_without_a_deactivated_classification_deletes_nothing()
    {
        _deactivated.List(Arg.Any<CancellationToken>()).Returns([]);

        var purged = await _service.PurgeAllAsync(Ct);

        purged.ShouldBe(new PurgeResult(0, 0));
        _instances.ReceivedCalls().ShouldBeEmpty();
    }
}
