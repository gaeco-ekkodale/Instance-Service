// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.Instance.Api.Messaging;

/// <summary>A state of <see cref="GraphOutboxWorker"/>.</summary>
public sealed record GraphOutboxState
{
    /// <summary>Rows of the outbox not published yet, as last counted; 0 when it is empty.</summary>
    public long Pending { get; init; }

    /// <summary>Rows published since the outbox was last empty; the size of the last round once it is empty again.</summary>
    public long Sent { get; init; }

    /// <summary>True while publishing fails and the worker tries again.</summary>
    public bool Retrying { get; init; }
}

/// <summary>
/// How far <see cref="GraphOutboxWorker"/> is with publishing the graph changes made through the REST
/// API. Written only by the worker; <see cref="Current"/> is read from any thread.
/// </summary>
public sealed class GraphOutboxProgress
{
    private GraphOutboxState _current = new();

    /// <summary>
    /// Raised after <see cref="Current"/> changed, on the worker's thread: a handler returns at once and
    /// does not throw.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>The latest state. Replaced as a whole, never changed, so any thread can read it.</summary>
    public GraphOutboxState Current => Volatile.Read(ref _current);

    /// <summary>The worker counted <paramref name="pending"/> rows before publishing them.</summary>
    public void Counted(long pending)
    {
        var current = Current;
        Set(current with
        {
            Pending = pending,
            // A new round once the outbox was empty.
            Sent = current.Pending == 0 && pending > 0 ? 0 : current.Sent,
        });
    }

    /// <summary>The broker has <paramref name="count"/> more rows.</summary>
    public void Published(int count)
    {
        var current = Current;
        Set(current with
        {
            Pending = Math.Max(0, current.Pending - count),
            Sent = current.Sent + count,
            Retrying = false,
        });
    }

    /// <summary>The outbox is empty, as far as this replica can tell.</summary>
    public void Empty() => Set(Current with { Pending = 0, Retrying = false });

    /// <summary>Publishing failed; the rows stay for the next attempt.</summary>
    public void Failed() => Set(Current with { Retrying = true });

    private void Set(GraphOutboxState next)
    {
        if (next == Current)
            return;
        Volatile.Write(ref _current, next);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
