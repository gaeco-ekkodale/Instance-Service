// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gremlin.Net.Driver.Exceptions;

namespace Gaeco.Instance.Infrastructure.Repositories;

/// <summary>
/// Keeps the graph reads of this process apart from its deletions of vertices and edges, and reads
/// again when a record was deleted while a read ran anyway.
/// </summary>
/// <remarks>
/// A Gremlin read is no snapshot. The graph reads select by classification across use cases, so
/// while the state topic deletes one use case, a traversal of another one steps onto vertices and
/// edges deleted a moment later, and ArcadeDB fails it with "Record #… not found". Retrying alone
/// does not help while a long deletion runs: every attempt meets the next deleted record. So a
/// deletion waits for the reads in flight and new reads wait for it (<see cref="Read{T}"/>,
/// <see cref="Delete"/>); a deletion takes about a second per thousand vertices. A deletion made by
/// another process is still met, and such a read is read again (<see cref="Retry{T}"/>).
/// </remarks>
public static class ConcurrentDeletes
{
    /// <summary>How often a read is tried.</summary>
    public const int Attempts = 4;

    // Held by a deletion while it runs; a read passes it on its way in, so it waits for a deletion
    // that holds or waits for it, and a deletion does not wait behind a stream of reads.
    private static readonly SemaphoreSlim Deleting = new(1, 1);
    private static readonly object Sync = new();
    private static int _reads;
    private static TaskCompletionSource? _readsDone;

    /// <summary>Runs a graph read while no deletion runs, again when it met a record deleted meanwhile.</summary>
    public static async Task<T> Read<T>(Func<Task<T>> read, CancellationToken ct = default)
    {
        await Deleting.WaitAsync(ct);
        lock (Sync)
            _reads++;
        Deleting.Release();

        try
        {
            return await Retry(read, ct);
        }
        finally
        {
            lock (Sync)
            {
                if (--_reads == 0)
                    _readsDone?.TrySetResult();
            }
        }
    }

    /// <summary>Runs a deletion of vertices or edges once the reads in flight are done, holding off new ones.</summary>
    public static async Task Delete(Func<Task> delete, CancellationToken ct = default)
    {
        await Deleting.WaitAsync(ct);
        try
        {
            Task? readsDone = null;
            lock (Sync)
            {
                if (_reads > 0)
                {
                    _readsDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    readsDone = _readsDone.Task;
                }
            }

            if (readsDone is not null)
                await readsDone.WaitAsync(ct);

            await delete();
        }
        finally
        {
            lock (Sync)
                _readsDone = null;
            Deleting.Release();
        }
    }

    /// <summary>Runs <paramref name="read"/>, again when it met a record deleted meanwhile.</summary>
    public static async Task<T> Retry<T>(Func<Task<T>> read, CancellationToken ct = default)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await read();
            }
            catch (Exception exception) when (attempt < Attempts && IsDeletedMeanwhile(exception))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(50 * attempt), ct);
            }
        }
    }

    /// <summary>Whether the read failed on a record that was deleted while it ran.</summary>
    public static bool IsDeletedMeanwhile(Exception exception) => exception switch
    {
        ResponseException response => response.Message.Contains("not found", StringComparison.OrdinalIgnoreCase)
            && (response.Message.Contains("Record", StringComparison.Ordinal) || response.Message.Contains("RecordNotFound", StringComparison.Ordinal)),
        AggregateException aggregate => aggregate.InnerExceptions.Any(IsDeletedMeanwhile),
        _ => exception.InnerException is { } inner && IsDeletedMeanwhile(inner),
    };
}
