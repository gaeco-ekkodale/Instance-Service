// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Domain.Models.Enums;
using Gaeco.Instance.Domain.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;

namespace Gaeco.Instance.Infrastructure.Repositories;

/// <summary>
/// <see cref="INodePositionStore"/> over the tables <c>position_board</c> and <c>node_position</c>.
/// </summary>
/// <remarks>
/// A write takes the next sequence of its board by updating the board's row, which holds every other
/// write of that board until it commits: sequences are committed in their order. The places go in as
/// one statement over arrays, so that the tens of thousands of an Arrange are one round trip.
/// Postgres only.
/// </remarks>
public class NodePositionStore(InstanceServiceDbContext dbContext) : INodePositionStore
{
    private const string NextSequence = """
        INSERT INTO position_board (use_case_id, board, sequence) VALUES (@useCase, @board, 1)
        ON CONFLICT (use_case_id, board) DO UPDATE SET sequence = position_board.sequence + 1
        RETURNING sequence
        """;

    private const string Insert = """
        INSERT INTO node_position (use_case_id, board, node_id, x, y, by_hand, sequence, updated_at, updated_by)
        SELECT @useCase, @board, n.id, n.x, n.y, @byHand, @sequence, now(), @updatedBy
        FROM unnest(@ids, @xs, @ys) AS n(id, x, y)
        """;

    private const string Replace = Insert + """

        ON CONFLICT (use_case_id, board, node_id) DO UPDATE SET
            x = excluded.x, y = excluded.y, by_hand = excluded.by_hand, sequence = excluded.sequence,
            updated_at = excluded.updated_at, updated_by = excluded.updated_by
        RETURNING node_id, x, y, by_hand
        """;

    private const string Fill = Insert + """

        ON CONFLICT (use_case_id, board, node_id) DO NOTHING
        RETURNING node_id, x, y, by_hand
        """;

    /// <inheritdoc />
    public async Task<BoardPlaces> Read(Guid useCaseId, string board, long since, CancellationToken ct = default)
    {
        // The sequence first: a write committed in between is read with the places, and read again
        // by its announcement, rather than missed.
        var sequence = await dbContext.PositionBoards.AsNoTracking()
            .Where(b => b.UseCaseId == useCaseId && b.Board == board)
            .Select(b => b.Sequence)
            .FirstOrDefaultAsync(ct);

        var nodes = await dbContext.NodePositions.AsNoTracking()
            .Where(p => p.UseCaseId == useCaseId && p.Board == board && p.Sequence > since)
            .Select(p => new PlacedNode(p.NodeId, p.X, p.Y, p.ByHand))
            .ToListAsync(ct);

        return new BoardPlaces(sequence, nodes);
    }

    /// <inheritdoc />
    public async Task<WrittenPlaces?> Write(
        Guid useCaseId, string board, IReadOnlyCollection<PlacedNode> nodes, Placement placement, string updatedBy, CancellationToken ct = default)
    {
        // A node given twice would have the statement change one row twice, which Postgres refuses.
        var last = new Dictionary<string, PlacedNode>(nodes.Count, StringComparer.Ordinal);
        foreach (var node in nodes)
            last[node.NodeId] = node;
        if (last.Count == 0)
            return null;

        var connection = (NpgsqlConnection)dbContext.Database.GetDbConnection();
        await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);
        var npgsqlTransaction = (NpgsqlTransaction)transaction.GetDbTransaction();

        long sequence;
        await using (var next = new NpgsqlCommand(NextSequence, connection, npgsqlTransaction))
        {
            next.Parameters.AddWithValue("useCase", useCaseId);
            next.Parameters.AddWithValue("board", board);
            sequence = (long)(await next.ExecuteScalarAsync(ct))!;
        }

        var written = new List<PlacedNode>(last.Count);
        await using (var write = new NpgsqlCommand(placement == Placement.Place ? Fill : Replace, connection, npgsqlTransaction))
        {
            write.Parameters.AddWithValue("useCase", useCaseId);
            write.Parameters.AddWithValue("board", board);
            write.Parameters.AddWithValue("byHand", placement == Placement.Move);
            write.Parameters.AddWithValue("sequence", sequence);
            write.Parameters.AddWithValue("updatedBy", updatedBy);
            write.Parameters.Add(new NpgsqlParameter("ids", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = last.Keys.ToArray() });
            write.Parameters.Add(new NpgsqlParameter("xs", NpgsqlDbType.Array | NpgsqlDbType.Real) { Value = last.Values.Select(n => n.X).ToArray() });
            write.Parameters.Add(new NpgsqlParameter("ys", NpgsqlDbType.Array | NpgsqlDbType.Real) { Value = last.Values.Select(n => n.Y).ToArray() });

            await using var reader = await write.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                written.Add(new PlacedNode(reader.GetString(0), reader.GetFloat(1), reader.GetFloat(2), reader.GetBoolean(3)));
        }

        // Every node had a place already: the sequence stays as it was.
        if (written.Count == 0)
        {
            await transaction.RollbackAsync(ct);
            return null;
        }

        await transaction.CommitAsync(ct);
        return new WrittenPlaces(sequence, written);
    }

    /// <inheritdoc />
    public async Task DeleteUseCase(Guid useCaseId, CancellationToken ct = default)
    {
        await dbContext.NodePositions.Where(p => p.UseCaseId == useCaseId).ExecuteDeleteAsync(ct);
        await dbContext.PositionBoards.Where(b => b.UseCaseId == useCaseId).ExecuteDeleteAsync(ct);
    }
}
