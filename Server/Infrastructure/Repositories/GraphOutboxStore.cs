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

namespace Gaeco.Instance.Infrastructure.Repositories;

/// <summary>
/// <see cref="IGraphOutboxStore"/> over PostgreSQL.
/// </summary>
/// <remarks>
/// A replica publishes while it holds a transaction-level advisory lock, so the replicas take turns
/// and keep the order of the rows. A replica that dies after publishing and before deleting leaves
/// the message to be published again: the router applies a single change once by its event id, and
/// a change batch, sent with a new batch id, changes nothing the second time.
/// </remarks>
public class GraphOutboxStore(InstanceServiceDbContext dbContext) : IGraphOutboxStore
{
    // Any number of the service's own; the advisory locks of PostgreSQL are per database.
    private const long PublishLock = 0x6f7574626f78;

    /// <inheritdoc />
    public void Add(OutboxMessage message) => dbContext.OutboxMessages.Add(message);

    /// <inheritdoc />
    public Task<long> CountPending(CancellationToken cancellationToken = default) =>
        dbContext.OutboxMessages.LongCountAsync(cancellationToken);

    /// <inheritdoc />
    public Task SaveAsync(CancellationToken cancellationToken = default) => dbContext.SaveChangesAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<OutboxPublishResult> PublishNext(Func<OutboxMessage, CancellationToken, Task> publish, CancellationToken cancellationToken = default)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var locked = await dbContext.Database
            .SqlQuery<bool>($"SELECT pg_try_advisory_xact_lock({PublishLock}) AS \"Value\"")
            .SingleAsync(cancellationToken);
        if (!locked)
            return OutboxPublishResult.Busy;

        var message = await dbContext.OutboxMessages.AsNoTracking().OrderBy(m => m.Id).FirstOrDefaultAsync(cancellationToken);
        if (message is null)
            return OutboxPublishResult.Empty;

        try
        {
            await publish(message, cancellationToken);
            await dbContext.OutboxMessages.Where(m => m.Id == message.Id).ExecuteDeleteAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return OutboxPublishResult.Published;
        }
        catch (Exception) when (message.BatchId is not null)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            await RenewBatchId(message.Id);
            throw;
        }
    }

    /// <summary>
    /// Gives a change batch a new id for its next attempt, as the contract asks. If that fails too,
    /// the old id is sent again, which is just as safe: the router ignores a batch it has completed,
    /// and an aborted attempt it never saw.
    /// </summary>
    private async Task RenewBatchId(long id)
    {
        try
        {
            Guid? batchId = Guid.NewGuid();
            await dbContext.OutboxMessages.Where(m => m.Id == id)
                .ExecuteUpdateAsync(setters => setters.SetProperty(m => m.BatchId, batchId), CancellationToken.None);
        }
        catch (Exception)
        {
            // The attempt's own failure is the one reported.
        }
    }
}
