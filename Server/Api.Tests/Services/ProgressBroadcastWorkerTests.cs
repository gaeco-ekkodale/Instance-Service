// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Projection;
using Gaeco.Guideline.Projection;
using Gaeco.Ontology.Projection;
using Gaeco.UseCase.Projection;
using Gaeco.Instance.Api.Dto;
using Gaeco.Instance.Api.Hubs;
using Gaeco.Instance.Api.Messaging;
using Gaeco.Instance.Api.Services;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace Gaeco.Instance.Api.Tests.Services;

/// <summary>
/// Every consumed stream reaches the clients of the progress hub when a stream reports a change, at
/// most once per interval.
/// </summary>
public class ProgressBroadcastWorkerTests
{
    private static readonly Guid Uc1 = Guid.Parse("6f1c0000-0000-0000-0000-0000000000c1");
    private static readonly Guid Uc2 = Guid.Parse("6f1c0000-0000-0000-0000-0000000000c2");

    private readonly IGuidelineProjectionProgress _guidelines = Substitute.For<IGuidelineProjectionProgress>();
    private readonly IOntologyProjectionProgress _ontologies = Substitute.For<IOntologyProjectionProgress>();
    private readonly IAccessProjectionProgress _accessRights = Substitute.For<IAccessProjectionProgress>();
    private readonly IUseCaseProjectionProgress _useCases = Substitute.For<IUseCaseProjectionProgress>();
    private readonly GraphChangesProgress _graphChanges = new();
    private readonly GraphOutboxProgress _graphOutbox = new();
    private readonly IClientProxy _clients = Substitute.For<IClientProxy>();
    private readonly List<IReadOnlyList<ConsumptionProgressDTO>> _sent = [];

    public ProgressBroadcastWorkerTests()
    {
        _guidelines.Current.Returns(new GuidelineProjectionProgress());
        _ontologies.Current.Returns(new OntologyProjectionProgress());
        _accessRights.Current.Returns(new AccessProjectionProgress());
        _useCases.Current.Returns(new UseCaseProjectionProgress());
        _clients.SendCoreAsync(ProgressHub.ProgressChangedEvent, Arg.Any<object?[]>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                lock (_sent)
                    _sent.Add((IReadOnlyList<ConsumptionProgressDTO>)call.Arg<object?[]>()[0]!);
                return Task.CompletedTask;
            });
    }

    [Fact]
    public void Snapshot_MapsEveryStream()
    {
        _guidelines.Current.Returns(new GuidelineProjectionProgress { Topics = new Dictionary<string, GuidelineTopicProgress> { ["g"] = new() { Pending = 5, Position = 3 } } });
        _ontologies.Current.Returns(new OntologyProjectionProgress { Topics = new Dictionary<string, OntologyTopicProgress> { ["o"] = new() { Pending = 1, Position = 7 } } });
        _accessRights.Current.Returns(new AccessProjectionProgress
        {
            Topics = new Dictionary<string, AccessTopicProgress> { ["rights"] = new() { Position = 2, CaughtUp = true }, ["groups"] = new() { Position = 4, CaughtUp = true } },
        });
        _useCases.Current.Returns(new UseCaseProjectionProgress { Topics = new Dictionary<string, UseCaseTopicProgress> { ["u"] = new() { Rebuilding = true, Position = 9 } } });
        _graphChanges.Set(Uc1, 10, 4, rebuilding: false, caughtUp: false);
        _graphChanges.Set(Uc2, 20, 3, rebuilding: false, caughtUp: true);
        _graphOutbox.Counted(3);
        _graphOutbox.Published(1);

        var snapshot = Progress().Snapshot();

        snapshot.ShouldBe(
        [
            // The projections send their read position as applied: a change means they applied something.
            new ConsumptionProgressDTO("guidelines", 5, 3, null, false),
            new ConsumptionProgressDTO("ontologies", 1, 7, null, false),
            new ConsumptionProgressDTO("accessRights", 0, 6, null, false),
            new ConsumptionProgressDTO("useCases", 0, 9, null, false, Rereading: true),
            // Caught up counts nothing pending; only the first is behind, so it names it.
            new ConsumptionProgressDTO("graphChanges", 4, 30, Uc1.ToString("D"), false),
            new ConsumptionProgressDTO("graphOutbox", 2, 1, null, false),
        ]);
    }

    [Fact]
    public void Snapshot_ShowsARebuildAsRereading_WithoutAnOpenBatch()
    {
        _guidelines.Current.Returns(new GuidelineProjectionProgress { Topics = new Dictionary<string, GuidelineTopicProgress> { ["g"] = new() { Position = 812, Rebuilding = true } } });
        _accessRights.Current.Returns(new AccessProjectionProgress { Topics = new Dictionary<string, AccessTopicProgress> { ["rights"] = new() { Rebuilding = true } } });
        // An empty topic kept from replacing two use cases.
        _graphChanges.Set(Uc1, 0, 0, rebuilding: true, caughtUp: false);
        _graphChanges.Set(Uc2, 0, 0, rebuilding: true, caughtUp: false);

        var snapshot = Progress().Snapshot();

        snapshot[0].ShouldBe(new ConsumptionProgressDTO("guidelines", 0, 812, null, false, Rereading: true));
        snapshot[2].ShouldBe(new ConsumptionProgressDTO("accessRights", 0, 0, null, false, Rereading: true));
        snapshot[4].ShouldBe(new ConsumptionProgressDTO("graphChanges", 0, 0, null, false, Rereading: true));
    }

    [Fact]
    public async Task ExecuteAsync_SendsWhenAStreamReportsAChange()
    {
        await using var worker = await StartAsync();

        // Changed, but not reported: nothing is sent, nothing is compared on a timer.
        _guidelines.Current.Returns(new GuidelineProjectionProgress { Topics = new Dictionary<string, GuidelineTopicProgress> { ["g"] = new() { Pending = 2 } } });
        await Task.Delay(ProgressBroadcastWorker.Interval * 3, TestContext.Current.CancellationToken);
        Sent().ShouldBeEmpty();

        _graphChanges.Set(Uc1, 0, 2, rebuilding: false, caughtUp: false);
        await WaitUntilAsync(() => Sent().Count == 1);
        await Task.Delay(ProgressBroadcastWorker.Interval * 3, TestContext.Current.CancellationToken);

        var sent = Sent().ShouldHaveSingleItem();
        sent[0].ShouldBe(new ConsumptionProgressDTO("guidelines", 2, 0, null, false));
        sent.Single(stream => stream.Source == "graphChanges").ShouldBe(new ConsumptionProgressDTO("graphChanges", 2, 0, Uc1.ToString("D"), false));
    }

    [Theory]
    [InlineData("guidelines")]
    [InlineData("ontologies")]
    [InlineData("accessRights")]
    [InlineData("useCases")]
    public async Task ExecuteAsync_SendsWhenAProjectionReportsAChange(string source)
    {
        await using var worker = await StartAsync();

        switch (source)
        {
            case "guidelines":
                _guidelines.Current.Returns(new GuidelineProjectionProgress { Topics = new Dictionary<string, GuidelineTopicProgress> { ["g"] = new() { Pending = 2 } } });
                _guidelines.Changed += Raise.Event();
                break;
            case "ontologies":
                _ontologies.Current.Returns(new OntologyProjectionProgress { Topics = new Dictionary<string, OntologyTopicProgress> { ["o"] = new() { Pending = 2 } } });
                _ontologies.Changed += Raise.Event();
                break;
            case "accessRights":
                _accessRights.Current.Returns(new AccessProjectionProgress { Topics = new Dictionary<string, AccessTopicProgress> { ["rights"] = new() { Pending = 2 } } });
                _accessRights.Changed += Raise.Event();
                break;
            case "useCases":
                _useCases.Current.Returns(new UseCaseProjectionProgress { Topics = new Dictionary<string, UseCaseTopicProgress> { ["u"] = new() { Pending = 2 } } });
                _useCases.Changed += Raise.Event();
                break;
        }
        await WaitUntilAsync(() => Sent().Count == 1);
        await Task.Delay(ProgressBroadcastWorker.Interval * 3, TestContext.Current.CancellationToken);

        Sent().ShouldHaveSingleItem().Single(stream => stream.Source == source)
            .ShouldBe(new ConsumptionProgressDTO(source, 2, 0, null, false));
    }

    [Fact]
    public async Task ExecuteAsync_ReportedWithoutVisibleChange_SendsNothing()
    {
        await using var worker = await StartAsync();

        // The reader has looked for its topics: reported, but the state is what was sent.
        _graphChanges.SetListed();
        await Task.Delay(ProgressBroadcastWorker.Interval * 2, TestContext.Current.CancellationToken);

        Sent().ShouldBeEmpty();
    }

    [Fact]
    public async Task ExecuteAsync_ManyChanges_SendsAtMostOncePerInterval_AndTheLastState()
    {
        await using var worker = await StartAsync();

        var started = DateTime.UtcNow;
        for (var i = 1; i <= 1000; i++)
        {
            _graphChanges.Set(Uc1, i, 1000 - i, rebuilding: false, caughtUp: false);
            if (i % 100 == 0)
                await Task.Delay(10, TestContext.Current.CancellationToken);
        }
        var elapsed = DateTime.UtcNow - started;
        await WaitUntilAsync(() => GraphChanges(Sent().LastOrDefault())?.Applied == 1000);

        // The first change goes out at once, then at most one message per interval.
        Sent().Count.ShouldBeLessThanOrEqualTo(2 + (int)(elapsed / ProgressBroadcastWorker.Interval));
        GraphChanges(Sent()[^1]).ShouldBe(new ConsumptionProgressDTO("graphChanges", 0, 1000, Uc1.ToString("D"), false));
    }

    private static ConsumptionProgressDTO? GraphChanges(IReadOnlyList<ConsumptionProgressDTO>? sent) =>
        sent?.Single(stream => stream.Source == "graphChanges");

    private async Task<RunningWorker> StartAsync()
    {
        var hub = Substitute.For<IHubContext<ProgressHub>>();
        hub.Clients.All.Returns(_clients);
        var worker = new ProgressBroadcastWorker(Progress(), hub, NullLogger<ProgressBroadcastWorker>.Instance);
        await worker.StartAsync(TestContext.Current.CancellationToken);
        // The worker takes its first snapshot and subscribes on a thread of its own.
        await Task.Delay(ProgressBroadcastWorker.Interval, TestContext.Current.CancellationToken);
        return new RunningWorker(worker);
    }

    private sealed class RunningWorker(ProgressBroadcastWorker worker) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() => await worker.StopAsync(CancellationToken.None);
    }

    private ConsumptionProgress Progress() =>
        new(_guidelines, _ontologies, _accessRights, _useCases, _graphChanges, _graphOutbox);

    private List<IReadOnlyList<ConsumptionProgressDTO>> Sent()
    {
        lock (_sent)
            return [.. _sent];
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("The condition did not become true in time.");
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
    }
}
