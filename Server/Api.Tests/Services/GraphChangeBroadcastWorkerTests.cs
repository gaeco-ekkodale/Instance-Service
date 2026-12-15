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
using Gaeco.Instance.Api.Hubs;
using Gaeco.Instance.Api.Services;
using Gaeco.Instance.Api.Utilities;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace Gaeco.Instance.Api.Tests.Services;

/// <summary>
/// A window of changes reaches the clients of a use case as one announcement, and a use case
/// written to repeatedly is announced once rather than once per write.
/// </summary>
public class GraphChangeBroadcastWorkerTests : IDisposable
{
    private static readonly Guid UseCaseId = Guid.Parse("3fa85f64-5717-4562-b3fc-2c963f66afa6");
    private static readonly Guid OtherUseCaseId = Guid.Parse("8a1b0c4d-2e3f-4a5b-9c8d-7e6f5a4b3c2d");

    /// <summary>
    /// How long a test waits for an announcement. Generous, because a healthy worker signals
    /// within one collection window and only a broken one ever pays this in full.
    /// </summary>
    private static readonly TimeSpan AnnouncementTimeout =
        GraphChangeBroadcastWorker.BroadcastWindow + TimeSpan.FromSeconds(10);

    private readonly IHubClients _clients = Substitute.For<IHubClients>();
    private readonly IClientProxy _proxy = Substitute.For<IClientProxy>();
    private readonly GraphChangeNotifier _notifier = new();

    /// <summary>Released once per announcement the worker sends.</summary>
    private readonly SemaphoreSlim _announcements = new(0);

    private GraphChangeBroadcastWorker CreateWorker()
    {
        var hub = Substitute.For<IHubContext<GraphHub>>();
        hub.Clients.Returns(_clients);
        _clients.Group(Arg.Any<string>()).Returns(_proxy);

        _proxy
            .When(proxy => proxy.SendCoreAsync(
                Arg.Any<string>(), Arg.Any<object?[]>(), Arg.Any<CancellationToken>()))
            .Do(_ => _announcements.Release());

        return new GraphChangeBroadcastWorker(
            _notifier, hub, Substitute.For<ILogger<GraphChangeBroadcastWorker>>());
    }

    /// <summary>
    /// Runs the worker until it has sent the expected number of announcements, then stops it.
    /// </summary>
    /// <remarks>
    /// Waits for the announcements rather than for the collection window to pass: stopping the
    /// worker cancels the window it is sitting in and discards everything collected in it, so a
    /// fixed wait that ends a moment early - which a loaded build agent is enough to cause -
    /// sees no announcement at all.
    /// <para>
    /// Everything a test queues has to be in the channel before this is called, so that it all
    /// lands in one window.
    /// </para>
    /// </remarks>
    /// <param name="worker">The worker to run.</param>
    /// <param name="expected">The number of announcements to wait for.</param>
    private async Task RunUntilAnnouncedAsync(GraphChangeBroadcastWorker worker, int expected)
    {
        await worker.StartAsync(CancellationToken.None);

        try
        {
            for (var i = 0; i < expected; i++)
            {
                var signalled = await _announcements.WaitAsync(AnnouncementTimeout);

                signalled.ShouldBeTrue(
                    $"the worker should have sent announcement {i + 1} of {expected}");
            }
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task AChange_IsAnnouncedToTheGroupOfItsUseCase()
    {
        var worker = CreateWorker();
        _notifier.NotifyChanged(UseCaseId);

        await RunUntilAnnouncedAsync(worker, 1);

        _clients.Received(1).Group(GraphHub.GroupFor(UseCaseId));
        // Without the nodes, the clients read the whole graph again.
        await _proxy.Received(1).SendCoreAsync(
            GraphHub.GraphChangedEvent,
            Arg.Is<object?[]>(args => args.Length == 3 && Equals(args[0], UseCaseId) && args[1] == null
                && ((IReadOnlyList<string>)args[2]!).Count == 0),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TheNodesChangedInAWindow_AreAnnouncedByID_EachWithItsLastChange()
    {
        var worker = CreateWorker();
        _notifier.NotifyChanged(UseCaseId, ["a", "b"], []);
        _notifier.NotifyChanged(UseCaseId, ["c"], ["a"]);
        _notifier.NotifyChanged(UseCaseId, ["d"], ["e"]);
        _notifier.NotifyChanged(UseCaseId, ["e"], []);

        await RunUntilAnnouncedAsync(worker, 1);

        var changes = AnnouncedChanges().ShouldHaveSingleItem().ShouldNotBeNull();
        changes.Upserted.ShouldBe(["b", "c", "d", "e"], ignoreOrder: true);
        changes.Deleted.ShouldBe(["a"]);
    }

    [Fact]
    public async Task TheChangesThatCausedAWindow_AreAnnouncedOnce_EvenWhenTheNodesAreNot()
    {
        var worker = CreateWorker();
        _notifier.NotifyChanged(UseCaseId, ["a"], [], "e-1");
        _notifier.NotifyChanged(UseCaseId, Ids(0, GraphHub.MaxAnnouncedIds + 1), [], "upload-42");
        _notifier.NotifyChanged(UseCaseId, ["b"], [], "upload-42");
        _notifier.NotifyChanged(UseCaseId, ["c"], []);

        await RunUntilAnnouncedAsync(worker, 1);

        AnnouncedChanges().ShouldHaveSingleItem().ShouldBeNull();
        AnnouncedCauses().ShouldHaveSingleItem().ShouldBe(["e-1", "upload-42"], ignoreOrder: true);
    }

    [Fact]
    public async Task AWindowWithAChangeOfUnknownNodes_AnnouncesNoNodes()
    {
        var worker = CreateWorker();
        _notifier.NotifyChanged(UseCaseId, ["a"], []);
        _notifier.NotifyChanged(UseCaseId);

        await RunUntilAnnouncedAsync(worker, 1);

        AnnouncedChanges().ShouldHaveSingleItem().ShouldBeNull();
    }

    [Fact]
    public async Task AWindowWithAsManyChangedNodesAsAllowed_AnnouncesThemAll()
    {
        var worker = CreateWorker();
        _notifier.NotifyChanged(UseCaseId, Ids(0, GraphHub.MaxAnnouncedIds - 1), []);
        _notifier.NotifyChanged(UseCaseId, [], Ids(GraphHub.MaxAnnouncedIds - 1, 1));

        await RunUntilAnnouncedAsync(worker, 1);

        var changes = AnnouncedChanges().ShouldHaveSingleItem().ShouldNotBeNull();
        changes.Upserted.Count.ShouldBe(GraphHub.MaxAnnouncedIds - 1);
        changes.Deleted.Count.ShouldBe(1);
    }

    [Fact]
    public async Task AWindowWithMoreChangedNodesThanAllowed_AnnouncesNoNodes()
    {
        var worker = CreateWorker();
        _notifier.NotifyChanged(UseCaseId, Ids(0, GraphHub.MaxAnnouncedIds), []);
        _notifier.NotifyChanged(UseCaseId, Ids(GraphHub.MaxAnnouncedIds, 1), []);

        await RunUntilAnnouncedAsync(worker, 1);

        AnnouncedChanges().ShouldHaveSingleItem().ShouldBeNull();
    }

    [Fact]
    public void AChangeOfMoreNodesThanAllowed_IsQueuedWithoutThem()
    {
        _notifier.NotifyChanged(UseCaseId, Ids(0, GraphHub.MaxAnnouncedIds), Ids(GraphHub.MaxAnnouncedIds, 1));

        _notifier.Reader.TryRead(out var change).ShouldBeTrue();
        change!.Nodes.ShouldBeNull();
    }

    [Fact]
    public async Task ChangedNodes_AreAnnouncedToTheirUseCaseOnly()
    {
        var worker = CreateWorker();
        _notifier.NotifyChanged(UseCaseId, ["a"], []);
        _notifier.NotifyChanged(OtherUseCaseId, ["b"], []);

        await RunUntilAnnouncedAsync(worker, 2);

        AnnouncedChanges().Select(changes => changes!.Upserted.Single()).ShouldBe(["a", "b"], ignoreOrder: true);
    }

    [Fact]
    public async Task RepeatedChangesOfOneUseCase_AreAnnouncedOnce()
    {
        var worker = CreateWorker();

        _notifier.NotifyChanged(UseCaseId);
        _notifier.NotifyChanged(UseCaseId);
        _notifier.NotifyChanged(UseCaseId);

        await RunUntilAnnouncedAsync(worker, 1);

        // The three writes shared a window, and a window holds a use case once - so there is
        // nothing left in the queue that a second announcement could come from.
        _clients.Received(1).Group(GraphHub.GroupFor(UseCaseId));
    }

    [Fact]
    public async Task ChangesOfSeveralUseCases_AreAnnouncedToEachGroup()
    {
        var worker = CreateWorker();

        _notifier.NotifyChanged(UseCaseId);
        _notifier.NotifyChanged(OtherUseCaseId);

        await RunUntilAnnouncedAsync(worker, 2);

        _clients.Received(1).Group(GraphHub.GroupFor(UseCaseId));
        _clients.Received(1).Group(GraphHub.GroupFor(OtherUseCaseId));
    }

    [Fact]
    public void NotifyChanged_WithoutUseCase_QueuesNothing()
    {
        _notifier.NotifyChanged(Guid.Empty);

        _notifier.Reader.TryRead(out _).ShouldBeFalse();
    }

    /// <summary>The node changes of every announcement sent.</summary>
    private List<GraphChanges?> AnnouncedChanges() =>
        _proxy.ReceivedCalls()
            .Where(call => call.GetMethodInfo().Name == nameof(IClientProxy.SendCoreAsync))
            .Select(call => (GraphChanges?)((object?[])call.GetArguments()[1]!)[1])
            .ToList();

    /// <summary>The changes that caused every announcement sent.</summary>
    private List<IReadOnlyList<string>> AnnouncedCauses() =>
        _proxy.ReceivedCalls()
            .Where(call => call.GetMethodInfo().Name == nameof(IClientProxy.SendCoreAsync))
            .Select(call => (IReadOnlyList<string>)((object?[])call.GetArguments()[1]!)[2]!)
            .ToList();

    private static string[] Ids(int start, int count) => [.. Enumerable.Range(start, count).Select(i => $"id-{i}")];

    public void Dispose() => _announcements.Dispose();
}
