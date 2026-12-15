// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Domain.Models.Messaging;
using Gaeco.Instance.Domain.Repositories;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Gaeco.Instance.Infrastructure.Repositories;

/// <summary><see cref="IConsumerCheckpointStore"/> over the table <c>consumer_checkpoint</c>.</summary>
public class ConsumerCheckpointStore(InstanceServiceDbContext dbContext) : IConsumerCheckpointStore
{
    /// <inheritdoc />
    public Task<ConsumerCheckpoint?> Load(string topic, CancellationToken cancellationToken = default) =>
        dbContext.ConsumerCheckpoints.AsNoTracking()
            .SingleOrDefaultAsync(c => c.Topic == topic && c.Partition == 0, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<ConsumerCheckpoint>> LoadAll(CancellationToken cancellationToken = default) =>
        await dbContext.ConsumerCheckpoints.AsNoTracking()
            .Where(c => c.Partition == 0)
            .OrderBy(c => c.Topic)
            .ToListAsync(cancellationToken);

    /// <inheritdoc />
    public async Task StartRebuild(
        string topic, string? topicId, long from, long generation, ConsumerCheckpoint? seen, string consumerGroup, CancellationToken cancellationToken = default)
    {
        var written = seen is null
            ? await dbContext.Database.ExecuteSqlRawAsync("""
                INSERT INTO consumer_checkpoint (topic, partition, next_offset, topic_id, generation, rebuilding, consumer_group, updated_at)
                VALUES (@topic, 0, @next, @topicId, @g, true, @group, now())
                ON CONFLICT (topic, partition) DO NOTHING
                """, [Text("topic", topic), Bigint("next", from), Text("topicId", topicId), Bigint("g", generation), Text("group", consumerGroup)], cancellationToken)
            : await dbContext.Database.ExecuteSqlRawAsync("""
                UPDATE consumer_checkpoint
                SET next_offset = @next, topic_id = @topicId, generation = @g, rebuilding = true, consumer_group = @group, updated_at = now()
                WHERE topic = @topic AND partition = 0 AND next_offset = @seenNext AND generation = @seenG AND rebuilding = @seenRebuilding
                """, [Text("topic", topic), Bigint("next", from), Text("topicId", topicId), Bigint("g", generation), Text("group", consumerGroup),
                    Bigint("seenNext", seen.NextOffset), Bigint("seenG", seen.Generation), Bool("seenRebuilding", seen.Rebuilding)], cancellationToken);
        if (written == 0)
            throw new CheckpointConflictException(topic);
    }

    /// <inheritdoc />
    public async Task Move(
        string topic, long from, long generation, bool rebuilding, long next, bool endRebuild, string consumerGroup, CancellationToken cancellationToken = default)
    {
        var moved = await dbContext.Database.ExecuteSqlRawAsync($"""
            UPDATE consumer_checkpoint
            SET next_offset = @next, {(endRebuild ? "rebuilding = false, " : "")}consumer_group = @group, updated_at = now()
            WHERE topic = @topic AND partition = 0 AND next_offset = @from AND generation = @g AND rebuilding = @rebuilding
            """, [Text("topic", topic), Bigint("next", next), Text("group", consumerGroup), Bigint("from", from), Bigint("g", generation),
                Bool("rebuilding", rebuilding)], cancellationToken);
        if (moved == 0)
            throw new CheckpointConflictException(topic);
    }

    /// <inheritdoc />
    public async Task Delete(string topic, long from, long generation, CancellationToken cancellationToken = default)
    {
        var deleted = await dbContext.Database.ExecuteSqlRawAsync("""
            DELETE FROM consumer_checkpoint WHERE topic = @topic AND partition = 0 AND next_offset = @from AND generation = @g
            """, [Text("topic", topic), Bigint("from", from), Bigint("g", generation)], cancellationToken);
        if (deleted == 0)
            throw new CheckpointConflictException(topic);
    }

    private static NpgsqlParameter Text(string name, string? value) => new(name, NpgsqlDbType.Text) { Value = (object?)value ?? DBNull.Value };

    private static NpgsqlParameter Bigint(string name, long value) => new(name, NpgsqlDbType.Bigint) { Value = value };

    private static NpgsqlParameter Bool(string name, bool value) => new(name, NpgsqlDbType.Boolean) { Value = value };
}
