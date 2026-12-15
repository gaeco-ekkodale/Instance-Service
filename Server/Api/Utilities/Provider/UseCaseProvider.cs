// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Projection;
using Gaeco.UseCase.Projection;

namespace Gaeco.Instance.Api.Utilities.Provider;

/// <summary>
/// The use cases a user can work in: the use cases in which the access projection
/// (<c>Gaeco.Access.Projection</c>) gives the user's groups any right, with name and description
/// from the use case projection (<c>Gaeco.UseCase.Projection</c>).
/// </summary>
public interface IUseCaseProvider
{
    /// <summary>
    /// The use cases in which any of the groups has a right, ordered by name. Use cases the use case
    /// projection does not know (yet) are left out.
    /// </summary>
    /// <param name="userGroupIds">The Keycloak ids of the user's groups.</param>
    /// <param name="ct">A cancellation token.</param>
    Task<IReadOnlyList<UseCaseInfo>> GetUseCasesAsync(IEnumerable<string> userGroupIds, CancellationToken ct = default);
}

/// <inheritdoc/>
public class UseCaseProvider(IAccessCatalog accessRights, IUseCaseCatalog useCases) : IUseCaseProvider
{
    /// <inheritdoc/>
    public async Task<IReadOnlyList<UseCaseInfo>> GetUseCasesAsync(IEnumerable<string> userGroupIds, CancellationToken ct = default)
    {
        // Group IDs that are no GUID cannot have a right.
        var groups = userGroupIds
            .Select(id => Guid.TryParse(id, out var group) ? group : (Guid?)null)
            .OfType<Guid>()
            .Distinct()
            .ToList();
        if (groups.Count == 0)
            return [];

        var useCaseIds = await accessRights.GetUseCaseIdsAsync(groups, ct);
        if (useCaseIds.Count == 0)
            return [];

        return await useCases.GetUseCasesAsync(useCaseIds, ct);
    }
}
