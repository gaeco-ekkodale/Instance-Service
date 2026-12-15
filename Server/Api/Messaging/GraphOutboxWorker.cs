// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Domain.Repositories;
using System.Threading.Channels;

namespace Gaeco.Instance.Api.Messaging;

/// <summary>Wakes <see cref="GraphOutboxWorker"/> when a request recorded changes.</summary>
public sealed class GraphOutboxSignal
{
    private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    /// <summary>Asks the worker to publish the outbox; called once the changes are committed.</summary>
    public void Wake() => _wake.Writer.TryWrite(true);

    /// <summary>Waits until <see cref="Wake"/> is called; returns at once if it was since the last wait or <see cref="Clear"/>.</summary>
    public async Task WaitAsync(CancellationToken ct) => await _wake.Reader.ReadAsync(ct);

    /// <summary>Forgets the wakes so far.</summary>
    public void Clear() => _wake.Reader.TryRead(out _);
}

/// <summary>
/// Publishes the outbox of the graph changes to the service's inbox, oldest first, one Kafka
/// transaction per row, and deletes each row once its transaction is committed.
/// </summary>
/// <remarks>
/// The worker publishes at its start, for rows a crashed instance left, and after that only with a
/// reason, so an idle service does not query its database:
/// <list type="bullet">
///   <item>a request committed changes (<see cref="GraphOutboxSignal"/>);</item>
///   <item>an attempt failed: tried again after <see cref="FirstBackoff"/>, doubled with every
///   further failure in a row up to <see cref="MaxBackoff"/>;</item>
///   <item>another replica held the publish lock: tried again after <see cref="BusyRetry"/> until
///   this replica finds the outbox empty itself, as the other one may have looked before a row of
///   this replica was committed.</item>
/// </list>
/// The producer is initialized first, before anything is sent: that aborts a transaction a crashed
/// instance left open. A failed initialization is tried again like a failed attempt. A failure, also
/// one whose outcome is unknown, leaves the row where it is, a change batch with a new batch id; the
/// router applies a batch sent again harmlessly.
/// </remarks>
public sealed class GraphOutboxWorker(
    IServiceScopeFactory scopes,
    GraphOutboxSignal signal,
    IGraphInboxProducer producer,
    GraphOutboxProgress progress,
    ILogger<GraphOutboxWorker> logger) : BackgroundService
{
    /// <summary>The wait after the first failure in a row.</summary>
    public static readonly TimeSpan FirstBackoff = TimeSpan.FromSeconds(1);

    /// <summary>The longest wait after a failure.</summary>
    public static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(30);

    /// <summary>The wait while another replica holds the publish lock.</summary>
    public static readonly TimeSpan BusyRetry = TimeSpan.FromSeconds(1);

    private bool _initialized;

    private TimeSpan _backoff = FirstBackoff;

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();

        try
        {
            while (true)
            {
                // The rows of the wakes so far are committed, so this attempt sees them.
                signal.Clear();
                if (await RunAsync(stoppingToken) is { } retry)
                    await Task.Delay(retry, stoppingToken);
                else
                    await signal.WaitAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown.
        }
    }

    /// <summary>Initializes the producer if it is not yet, and publishes the outbox.</summary>
    /// <returns>How long to wait before the next attempt; null once the outbox is empty.</returns>
    private async Task<TimeSpan?> RunAsync(CancellationToken stoppingToken)
    {
        _initialized = _initialized || await TryInitializeAsync(stoppingToken);
        if (!_initialized)
            return NextBackoff();

        try
        {
            var empty = await PublishAsync(stoppingToken);
            _backoff = FirstBackoff;
            return empty ? null : BusyRetry;
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            progress.Failed();
            logger.LogError(exception, "Publishing the graph outbox failed; it is tried again.");
            return NextBackoff();
        }
    }

    /// <summary>
    /// Initializes the producer; a failure, e.g. while the client is still missing in Keycloak, is
    /// logged and tried again.
    /// </summary>
    private async Task<bool> TryInitializeAsync(CancellationToken stoppingToken)
    {
        try
        {
            await producer.InitializeAsync(stoppingToken);
            return true;
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Initializing the graph inbox producer failed; it is tried again.");
            return false;
        }
    }

    /// <summary>The wait after a failure, doubled for the next one up to <see cref="MaxBackoff"/>.</summary>
    private TimeSpan NextBackoff()
    {
        var delay = _backoff;
        _backoff = delay * 2 < MaxBackoff ? delay * 2 : MaxBackoff;
        return delay;
    }

    /// <summary>Publishes everything in the outbox, counted first for <see cref="GraphOutboxProgress"/>.</summary>
    /// <returns>True once the outbox is empty; false when another replica held the publish lock.</returns>
    public async Task<bool> PublishAsync(CancellationToken cancellationToken)
    {
        using (var scope = scopes.CreateScope())
            progress.Counted(await scope.ServiceProvider.GetRequiredService<IGraphOutboxStore>().CountPending(cancellationToken));

        while (true)
        {
            using var scope = scopes.CreateScope();
            var outbox = scope.ServiceProvider.GetRequiredService<IGraphOutboxStore>();

            switch (await outbox.PublishNext(producer.PublishAsync, cancellationToken))
            {
                case OutboxPublishResult.Published:
                    progress.Published(1);
                    break;
                case OutboxPublishResult.Empty:
                    progress.Empty();
                    return true;
                case OutboxPublishResult.Busy:
                    // The rows stay counted until this replica finds the outbox empty.
                    return false;
            }
        }
    }
}
