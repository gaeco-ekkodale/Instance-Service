// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Infrastructure;
using Gaeco.Instance.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Gaeco.Instance.Api.Services;

/// <summary>
/// Empties the graph in ArcadeDB at startup when PostgreSQL holds no instance: the graph is then
/// read again from the state topics, and a vertex left from before would belong to no use case.
/// </summary>
/// <remarks>
/// Runs after the migrations and <see cref="ArcadeDbSchemaInitializer"/>, before the consumers.
/// A vertex is written before its metadata row, so a vertex without rows is at most the start of a
/// batch that was not completed, which the consumer reads again.
/// </remarks>
public sealed class OrphanedGraphCleaner(
    IServiceScopeFactory scopes,
    ArcadeDbHttp arcade,
    ILogger<OrphanedGraphCleaner> logger) : IHostedService
{
    /// <summary>How many vertices one transaction deletes.</summary>
    private const int ChunkSize = 1000;

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        using (var scope = scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<InstanceServiceDbContext>();
            if (!db.Database.IsRelational() || await db.InstanceMetadata.AnyAsync(cancellationToken))
                return;
        }

        var left = await Count(cancellationToken);
        if (left == 0)
            return;

        logger.LogInformation("No instance in PostgreSQL but {Count} vertices in ArcadeDB: emptying the graph before the state topics are read.", left);
        while (left > 0)
        {
            await arcade.Script($"BEGIN; DELETE FROM Instance LIMIT {ChunkSize}; COMMIT RETRY 10;", ct: cancellationToken);
            left = await Count(cancellationToken);
        }

        logger.LogInformation("Emptied the graph.");
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private async Task<long> Count(CancellationToken ct)
    {
        var result = await arcade.Sql("SELECT count(*) AS n FROM Instance", ct: ct);
        return result.ValueKind == System.Text.Json.JsonValueKind.Array && result.GetArrayLength() > 0
            ? result[0].GetProperty("n").GetInt64()
            : 0;
    }
}
