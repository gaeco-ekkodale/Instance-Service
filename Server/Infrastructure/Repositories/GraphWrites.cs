// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.Instance.Infrastructure.Repositories;

/// <summary>
/// Lets one writer of the shared graph of this process run at a time: a batch of the state topics,
/// a step of removing a deleted use case, a purge.
/// </summary>
/// <remarks>
/// Whether a node or an edge is deleted depends on which use cases hold it. A batch reads that at
/// its start and writes at its end; a removal running in between would delete a node the batch is
/// about to hold for another use case.
/// </remarks>
public static class GraphWrites
{
    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>Runs <paramref name="write"/> once no other writer of the graph runs.</summary>
    public static async Task<T> Run<T>(Func<Task<T>> write, CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct);
        try
        {
            return await write();
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>Runs <paramref name="write"/> once no other writer of the graph runs.</summary>
    public static Task Run(Func<Task> write, CancellationToken ct = default) =>
        Run(async () =>
        {
            await write();
            return true;
        }, ct);
}
