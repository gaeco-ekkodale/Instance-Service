// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Gaeco.Instance.Infrastructure.Repositories;

/// <summary><see cref="IDeletedUseCaseStore"/> over the table <c>deleted_use_case</c>.</summary>
public class DeletedUseCaseStore(InstanceServiceDbContext dbContext) : IDeletedUseCaseStore
{
    /// <inheritdoc />
    public async Task Add(Guid useCaseId, CancellationToken ct = default)
    {
        var stored = await dbContext.DeletedUseCases.FirstOrDefaultAsync(deleted => deleted.UseCaseId == useCaseId, ct);
        if (stored is null)
            dbContext.DeletedUseCases.Add(new DeletedUseCase { UseCaseId = useCaseId });
        else if (stored.CleanedAt is not null)
            stored.CleanedAt = null;
        else
            return;

        await dbContext.SaveChangesAsync(ct);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DeletedUseCase>> List(CancellationToken ct = default) =>
        await dbContext.DeletedUseCases
            .AsNoTracking()
            .Where(deleted => deleted.CleanedAt == null)
            .OrderBy(deleted => deleted.Since)
            .ToListAsync(ct);

    /// <inheritdoc />
    public async Task<IReadOnlySet<Guid>> Deleted(CancellationToken ct = default) =>
        (await dbContext.DeletedUseCases
            .AsNoTracking()
            .Select(deleted => deleted.UseCaseId)
            .ToListAsync(ct))
        .ToHashSet();

    /// <inheritdoc />
    public async Task MarkCleaned(Guid useCaseId, CancellationToken ct = default)
    {
        var stored = await dbContext.DeletedUseCases.FirstOrDefaultAsync(deleted => deleted.UseCaseId == useCaseId, ct);
        if (stored is null || stored.CleanedAt is not null)
            return;

        stored.CleanedAt = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(ct);
    }

    /// <inheritdoc />
    public Task Remove(Guid useCaseId, CancellationToken ct = default) =>
        dbContext.DeletedUseCases
            .Where(deleted => deleted.UseCaseId == useCaseId)
            .ExecuteDeleteAsync(ct);
}
