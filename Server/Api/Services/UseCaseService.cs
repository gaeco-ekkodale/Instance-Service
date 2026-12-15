// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Api.Messaging;
using Gaeco.Instance.Api.Utilities.Provider;

namespace Gaeco.Instance.Api.Services;

/// <summary>
/// Reads the use cases the caller can work in.
/// </summary>
public interface IUseCaseService
{
    /// <summary>
    /// The use cases assigned to the service (<see cref="IAssignedUseCases"/>) in which the caller's user
    /// groups have any right, ordered by name, see <see cref="IUseCaseProvider.GetUseCasesAsync"/>.
    /// </summary>
    /// <param name="token">The bearer token of the caller; it carries the user groups.</param>
    /// <param name="ct">A cancellation token.</param>
    Task<List<Dto.UseCase>> GetUseCasesAsync(string token, CancellationToken ct = default);
}

/// <inheritdoc/>
public class UseCaseService(IUserGroupProvider userGroupProvider, IUseCaseProvider useCaseProvider, IAssignedUseCases assignedUseCases) : IUseCaseService
{
    /// <inheritdoc/>
    public async Task<List<Dto.UseCase>> GetUseCasesAsync(string token, CancellationToken ct = default)
    {
        var groupIds = await userGroupProvider.GetUserGroupIdsAsync(token, ct);
        var useCases = await useCaseProvider.GetUseCasesAsync(groupIds, ct);
        if (useCases.Count == 0)
            return [];

        var assigned = await assignedUseCases.GetAsync(ct);
        return useCases
            .Where(u => assigned.Contains(u.UseCaseId))
            .Select(u => new Dto.UseCase { Id = u.UseCaseId.ToString("D"), Name = u.Name, Description = u.Description })
            .ToList();
    }
}
