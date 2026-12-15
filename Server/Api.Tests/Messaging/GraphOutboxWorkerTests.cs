// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Api.Messaging;
using Gaeco.Instance.Domain.Models.Messaging;
using Gaeco.Instance.Domain.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;
using System.Diagnostics;
using System.Threading.Channels;

namespace Gaeco.Instance.Api.Tests.Messaging;

/// <summary>
/// The outbox worker queries the database only with a reason: at its start, on the signal, after a
/// failure with a growing wait, and shortly after another replica held the publish lock.
/// </summary>
public sealed class GraphOutboxWorkerTests
{
    /// <summary>A while an idle worker stays without a query.</summary>
    private static readonly TimeSpan Idle = TimeSpan.FromSeconds(6);

    /// <summary>Longer than the waits the tests let the worker make.</summary>
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(2.5);

    /// <summary>What the timer may fire early.</summary>
    private static readonly TimeSpan Slack = TimeSpan.FromMilliseconds(100);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task At_its_start_the_worker_publishes_what_is_left_and_then_queries_nothing_until_it_is_signalled()
    {
        // A crashed instance left a row.
        var outbox = new ScriptedOutbox(Published);
        var signal = new GraphOutboxSignal();
        await using var worker = await StartAsync(outbox, signal);

        await outbox.NextAttemptAsync();
        await outbox.NextAttemptAsync();
        (await outbox.AttemptWithinAsync(Idle)).ShouldBeFalse();
        outbox.Counts.ShouldBe(1);
        worker.Progress.Current.ShouldBe(new GraphOutboxState { Sent = 1 });

        signal.Wake();
        await outbox.NextAttemptAsync();
        (await outbox.AttemptWithinAsync(Quiet)).ShouldBeFalse();
        outbox.Counts.ShouldBe(2);
    }

    [Fact]
    public async Task A_failed_attempt_is_tried_again_after_a_growing_wait_until_it_succeeds()
    {
        var outbox = new ScriptedOutbox(Fails, Fails, Published);
        var signal = new GraphOutboxSignal();
        var progress = new GraphOutboxProgress();
        var seen = new List<GraphOutboxState>();
        progress.Changed += (_, _) => seen.Add(progress.Current);
        await using var worker = await StartAsync(outbox, signal, progress: progress);

        var first = await outbox.NextAttemptAsync();
        // A request does not cut the wait short.
        signal.Wake();
        var second = await outbox.NextAttemptAsync();
        var third = await outbox.NextAttemptAsync();
        await outbox.NextAttemptAsync();
        (await outbox.AttemptWithinAsync(Quiet)).ShouldBeFalse();

        (second - first).ShouldBeGreaterThan(GraphOutboxWorker.FirstBackoff - Slack);
        (third - second).ShouldBeGreaterThan(GraphOutboxWorker.FirstBackoff * 2 - Slack);
        seen.ShouldBe([new GraphOutboxState { Retrying = true }, new GraphOutboxState { Sent = 1 }]);
    }

    [Fact]
    public async Task A_failed_initialization_at_the_start_is_tried_again_without_a_signal()
    {
        var outbox = new ScriptedOutbox();
        // The client is missing in Keycloak at the first attempt.
        var producer = Substitute.For<IGraphInboxProducer>();
        var attempts = 0;
        producer.InitializeAsync(Arg.Any<CancellationToken>()).Returns(_ =>
            Interlocked.Increment(ref attempts) == 1
                ? Task.FromException(new InvalidOperationException("token endpoint: invalid_client"))
                : Task.CompletedTask);
        await using var worker = await StartAsync(outbox, new GraphOutboxSignal(), producer);

        await outbox.NextAttemptAsync();
        (await outbox.AttemptWithinAsync(Quiet)).ShouldBeFalse();

        attempts.ShouldBe(2);
    }

    [Fact]
    public async Task While_another_replica_holds_the_publish_lock_the_worker_tries_again_shortly_until_it_finds_the_outbox_empty()
    {
        // The other replica may have found the outbox empty before this replica's row was committed.
        var outbox = new ScriptedOutbox(Busy, Busy, Published) { Pending = 1 };
        var signal = new GraphOutboxSignal();
        var progress = new GraphOutboxProgress();
        var seen = new List<GraphOutboxState>();
        progress.Changed += (_, _) => seen.Add(progress.Current);
        await using var worker = await StartAsync(outbox, signal, progress: progress);

        var first = await outbox.NextAttemptAsync();
        var second = await outbox.NextAttemptAsync();
        await outbox.NextAttemptAsync();
        await outbox.NextAttemptAsync();
        (await outbox.AttemptWithinAsync(Quiet)).ShouldBeFalse();

        (second - first).ShouldBeGreaterThan(GraphOutboxWorker.BusyRetry - Slack);
        // The row stays pending until this replica has published it.
        seen.ShouldBe([new GraphOutboxState { Pending = 1 }, new GraphOutboxState { Sent = 1 }]);
    }

    private static OutboxPublishResult Published() => OutboxPublishResult.Published;

    private static OutboxPublishResult Busy() => OutboxPublishResult.Busy;

    private static OutboxPublishResult Fails() => throw new InvalidOperationException("broker down");

    private static async Task<RunningWorker> StartAsync(
        ScriptedOutbox outbox, GraphOutboxSignal signal, IGraphInboxProducer? producer = null, GraphOutboxProgress? progress = null)
    {
        var services = new ServiceCollection().AddSingleton<IGraphOutboxStore>(outbox).BuildServiceProvider();
        progress ??= new GraphOutboxProgress();
        var worker = new GraphOutboxWorker(services.GetRequiredService<IServiceScopeFactory>(), signal,
            producer ?? Substitute.For<IGraphInboxProducer>(), progress, NullLogger<GraphOutboxWorker>.Instance);
        await worker.StartAsync(Ct);
        return new RunningWorker(worker, services, progress);
    }

    private sealed record RunningWorker(GraphOutboxWorker Worker, ServiceProvider Services, GraphOutboxProgress Progress) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await Worker.StopAsync(CancellationToken.None);
            Worker.Dispose();
            await Services.DisposeAsync();
        }
    }

    /// <summary>
    /// An outbox whose attempts to publish answer from a script, then as empty; it records when each
    /// attempt came and how often the rows were counted.
    /// </summary>
    private sealed class ScriptedOutbox(params Func<OutboxPublishResult>[] script) : IGraphOutboxStore
    {
        private readonly Queue<Func<OutboxPublishResult>> _script = new(script);
        private readonly Channel<TimeSpan> _attempts = Channel.CreateUnbounded<TimeSpan>();
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private int _counts;

        /// <summary>What counting the rows answers.</summary>
        public long Pending { get; init; }

        /// <summary>How often the rows were counted.</summary>
        public int Counts => Volatile.Read(ref _counts);

        /// <summary>When the next attempt came.</summary>
        public async Task<TimeSpan> NextAttemptAsync()
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            return await _attempts.Reader.ReadAsync(timeout.Token);
        }

        /// <summary>Whether an attempt comes within <paramref name="wait"/>.</summary>
        public async Task<bool> AttemptWithinAsync(TimeSpan wait)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(wait);
            try
            {
                return await _attempts.Reader.WaitToReadAsync(timeout.Token);
            }
            catch (OperationCanceledException) when (!Ct.IsCancellationRequested)
            {
                return false;
            }
        }

        public void Add(OutboxMessage message) => throw new NotSupportedException();

        public Task SaveAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<long> CountPending(CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _counts);
            return Task.FromResult(Pending);
        }

        public Task<OutboxPublishResult> PublishNext(Func<OutboxMessage, CancellationToken, Task> publish, CancellationToken cancellationToken = default)
        {
            _attempts.Writer.TryWrite(_clock.Elapsed);
            return Task.FromResult(_script.TryDequeue(out var next) ? next() : OutboxPublishResult.Empty);
        }
    }
}
