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
using System.IdentityModel.Tokens.Jwt;

namespace Gaeco.Instance.Api.Utilities.Provider;

/// <summary>
/// The caller's user groups: the <c>groups</c> claim of the token, resolved against the user groups
/// of the access projection (<c>Gaeco.Access.Projection</c>) in this service's database.
/// </summary>
public interface IUserGroupProvider
{
    /// <summary>
    /// The Keycloak ids of the groups the <c>groups</c> claim of the token names. Groups the projection
    /// does not know are left out.
    /// </summary>
    /// <param name="token">The bearer token of the caller.</param>
    /// <param name="ct">Cancels the read, e.g. when the caller is gone.</param>
    Task<List<string>> GetUserGroupIdsAsync(string token, CancellationToken ct = default);
}

/// <inheritdoc/>
public class UserGroupProvider(IAccessCatalog catalog) : IUserGroupProvider
{
    // Written by the Keycloak group membership mapper, with full paths such as /Planners.
    private const string GroupsClaim = "groups";

    // Scoped: a request asks once per service it passes, and the answer stays the same for it.
    private readonly Dictionary<string, List<string>> _resolved = new(StringComparer.Ordinal);

    /// <inheritdoc/>
    public async Task<List<string>> GetUserGroupIdsAsync(string token, CancellationToken ct = default)
    {
        if (!_resolved.TryGetValue(token, out var groupIds))
        {
            var groupClaims = new JwtSecurityTokenHandler().ReadJwtToken(token).Claims
                .Where(c => c.Type == GroupsClaim)
                .Select(c => c.Value);

            var resolved = await catalog.ResolveUserGroupIdsAsync(groupClaims, ct);
            _resolved[token] = groupIds = resolved.Select(id => id.ToString()).ToList();
        }

        // A copy, so that no caller changes what the next one is given.
        return [.. groupIds];
    }
}
