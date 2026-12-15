// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.IdentityModel.Tokens.Jwt;
using Gaeco.Instance.Domain.Models.Navigation;
using Gaeco.Instance.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Gaeco.Instance.Api.Services;

/// <summary>Settings of the edit locks, section <c>InstanceLocks</c>.</summary>
public class InstanceLockOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "InstanceLocks";

    /// <summary>How long a lock lasts after the last change of its holder.</summary>
    public int Minutes { get; set; } = 15;
}

/// <summary>The lock state of one element as a caller sees it.</summary>
public class LockState
{
    /// <summary>The element.</summary>
    public string InstanceId { get; set; } = string.Empty;

    /// <summary>The name of the user holding the lock.</summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>Whether the caller holds the lock.</summary>
    public bool IsOwn { get; set; }

    /// <summary>When the lock ends unless its holder changes the element again.</summary>
    public DateTimeOffset ExpiresAt { get; set; }
}

/// <summary>Thrown when a caller changes an element another user is editing; answered with 409.</summary>
public class InstanceLockedException(LockState state)
    : Exception($"The element is being edited by {state.UserName} until {state.ExpiresAt:u}.")
{
    /// <summary>The lock held by the other user.</summary>
    public LockState Lock { get; } = state;
}

/// <summary>
/// Locks elements while a user edits them in this service's client, so two users of the client do
/// not change the same element at once. The locks are this service's own data and bind only its own
/// writes; changes of other modules meet an edit in the event router, which merges them.
/// </summary>
public interface IInstanceLockService
{
    /// <summary>
    /// Takes or extends the caller's lock on each element no one else holds. Elements locked by
    /// others keep their lock and are returned with it.
    /// </summary>
    /// <returns>The lock state of every requested element after the call.</returns>
    Task<IReadOnlyList<LockState>> AcquireAsync(Guid useCaseId, IReadOnlyCollection<string> instanceIds, string token, CancellationToken ct = default);

    /// <summary>
    /// Releases the caller's locks on the elements; with <paramref name="force"/>, the locks of others as well.
    /// </summary>
    /// <param name="instanceIds">The elements.</param>
    /// <param name="force">Whether the locks of others are released too; the caller has to be an admin, which the endpoint checks.</param>
    /// <param name="token">The bearer token of the caller.</param>
    /// <param name="ct">Cancels the write.</param>
    Task ReleaseAsync(IReadOnlyCollection<string> instanceIds, bool force, string token, CancellationToken ct = default);

    /// <summary>The active locks among the elements.</summary>
    Task<IReadOnlyList<LockState>> GetAsync(IReadOnlyCollection<string> instanceIds, string token, CancellationToken ct = default);

    /// <summary>Refuses a change of elements another user holds an active lock on.</summary>
    /// <exception cref="InstanceLockedException">Another user holds an active lock on one of the elements.</exception>
    Task EnsureNotLockedByOthersAsync(IReadOnlyCollection<string> instanceIds, string token, CancellationToken ct = default);
}

/// <inheritdoc/>
public class InstanceLockService(InstanceServiceDbContext context, IOptions<InstanceLockOptions> options, TimeProvider clock) : IInstanceLockService
{
    /// <inheritdoc/>
    public async Task<IReadOnlyList<LockState>> AcquireAsync(Guid useCaseId, IReadOnlyCollection<string> instanceIds, string token, CancellationToken ct = default)
    {
        var caller = Caller.From(token);
        var now = clock.GetUtcNow();
        var expiresAt = now.AddMinutes(options.Value.Minutes);
        var ids = instanceIds.Distinct(StringComparer.Ordinal).ToList();

        var existing = await context.InstanceLocks.Where(l => ids.Contains(l.InstanceId)).ToDictionaryAsync(l => l.InstanceId, ct);

        foreach (var id in ids)
        {
            if (!existing.TryGetValue(id, out var current))
            {
                var created = new InstanceLock { InstanceId = id, UseCaseId = useCaseId, UserId = caller.Id, UserName = caller.Name, LockedAt = now, ExpiresAt = expiresAt };
                context.InstanceLocks.Add(created);
                existing[id] = created;
            }
            else if (current.UserId == caller.Id || current.ExpiresAt <= now)
            {
                if (current.UserId != caller.Id)
                    current.LockedAt = now;

                current.UseCaseId = useCaseId;
                current.UserId = caller.Id;
                current.UserName = caller.Name;
                current.ExpiresAt = expiresAt;
            }
        }

        try
        {
            await context.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Someone locked one of the elements in between: report what holds now.
            context.ChangeTracker.Clear();
            return await GetAsync(ids, token, ct);
        }

        return ids.Select(id => State(existing[id], caller)).ToList();
    }

    /// <inheritdoc/>
    public async Task ReleaseAsync(IReadOnlyCollection<string> instanceIds, bool force, string token, CancellationToken ct = default)
    {
        var caller = Caller.From(token);
        var ids = instanceIds.Distinct(StringComparer.Ordinal).ToList();
        var locks = await context.InstanceLocks
            .Where(l => ids.Contains(l.InstanceId) && (force || l.UserId == caller.Id))
            .ToListAsync(ct);

        context.InstanceLocks.RemoveRange(locks);
        await context.SaveChangesAsync(ct);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<LockState>> GetAsync(IReadOnlyCollection<string> instanceIds, string token, CancellationToken ct = default)
    {
        var caller = Caller.From(token);
        var now = clock.GetUtcNow();
        var ids = instanceIds.Distinct(StringComparer.Ordinal).ToList();

        var locks = await context.InstanceLocks.AsNoTracking()
            .Where(l => ids.Contains(l.InstanceId) && l.ExpiresAt > now)
            .ToListAsync(ct);

        return locks.Select(l => State(l, caller)).ToList();
    }

    /// <inheritdoc/>
    public async Task EnsureNotLockedByOthersAsync(IReadOnlyCollection<string> instanceIds, string token, CancellationToken ct = default)
    {
        var other = (await GetAsync(instanceIds, token, ct)).FirstOrDefault(state => !state.IsOwn);
        if (other is not null)
            throw new InstanceLockedException(other);
    }

    private static LockState State(InstanceLock instanceLock, Caller caller) => new()
    {
        InstanceId = instanceLock.InstanceId,
        UserName = instanceLock.UserName,
        IsOwn = instanceLock.UserId == caller.Id,
        ExpiresAt = instanceLock.ExpiresAt,
    };

    /// <summary>
    /// Who calls, read from the bearer token without validating it again: the request has been
    /// authenticated before.
    /// </summary>
    private sealed record Caller(string Id, string Name)
    {
        public static Caller From(string token)
        {
            JwtSecurityToken jwt;
            try
            {
                jwt = new JwtSecurityTokenHandler().ReadJwtToken(token);
            }
            catch (ArgumentException)
            {
                throw new UnauthorizedAccessException("The token cannot be read.");
            }

            var id = jwt.Subject ?? throw new UnauthorizedAccessException("The token names no subject.");
            var name = Claim(jwt, "name") ?? Claim(jwt, "preferred_username") ?? id;
            return new Caller(id, name);
        }

        private static string? Claim(JwtSecurityToken jwt, string type) =>
            jwt.Claims.FirstOrDefault(claim => claim.Type == type)?.Value;
    }
}

/// <summary>
/// Refuses updates and deletes of elements another user is editing; everything else is passed to
/// the wrapped service unchanged.
/// </summary>
public class LockingInstanceManagementService(IInstanceManagementService inner, IInstanceLockService locks) : IInstanceManagementService
{
    /// <inheritdoc/>
    public Task<GraphWriteResult> CreateAsync(Guid useCaseId, CreateInstanceCommand command, string token, CancellationToken ct = default) =>
        inner.CreateAsync(useCaseId, command, token, ct);

    /// <inheritdoc/>
    public async Task<GraphWriteResult> UpdateAsync(Guid useCaseId, UpdateInstanceCommand command, string token, CancellationToken ct = default)
    {
        await locks.EnsureNotLockedByOthersAsync([command.Instance.Id], token, ct);
        return await inner.UpdateAsync(useCaseId, command, token, ct);
    }

    /// <inheritdoc/>
    public async Task<GraphWriteResult> UpdateAllAsync(Guid useCaseId, IReadOnlyList<UpdateInstanceCommand> commands, string token, CancellationToken ct = default)
    {
        await locks.EnsureNotLockedByOthersAsync(commands.Select(c => c.Instance.Id).ToList(), token, ct);
        return await inner.UpdateAllAsync(useCaseId, commands, token, ct);
    }

    /// <inheritdoc/>
    public async Task<GraphWriteResult> DeleteAsync(Guid useCaseId, InstanceMetadataResult instance, string token, CancellationToken ct = default)
    {
        await locks.EnsureNotLockedByOthersAsync([instance.Metadata.Id], token, ct);
        return await inner.DeleteAsync(useCaseId, instance, token, ct);
    }

    /// <inheritdoc/>
    public async Task<GraphWriteResult> DeleteAllAsync(Guid useCaseId, IReadOnlyList<InstanceMetadataResult> instances, string token, CancellationToken ct = default)
    {
        await locks.EnsureNotLockedByOthersAsync(instances.Select(i => i.Metadata.Id).ToList(), token, ct);
        return await inner.DeleteAllAsync(useCaseId, instances, token, ct);
    }

    /// <inheritdoc/>
    public Task<GraphWriteResult> RestoreAsync(Guid useCaseId, InstanceMetadataResult instance, long? basedOn, string token, CancellationToken ct = default) =>
        inner.RestoreAsync(useCaseId, instance, basedOn, token, ct);
}
