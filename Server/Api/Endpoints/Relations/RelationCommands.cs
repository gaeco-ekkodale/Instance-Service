// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Api.Mapping;
using Gaeco.Instance.Api.Services;
using Gaeco.Instance.Infrastructure.Exceptions;

namespace Gaeco.Instance.Api.Endpoints.Relations;

/// <summary>
/// Creating one and creating several relations is the same command.
/// </summary>
internal static class RelationCommands
{
    /// <summary>
    /// Maps the given relation DTOs and creates the relations.
    /// </summary>
    /// <returns>
    /// The result, or the message of the not found error if a subject or object does not exist.
    /// </returns>
    public static async Task<(GraphWriteResult? Result, string? NotFound)> CreateAsync(
        IRelationService relations,
        HttpContext httpContext,
        Guid useCaseId,
        IEnumerable<Dto.Request.CreateRelation> relationDtos,
        CancellationToken ct)
    {
        try
        {
            // The bearer token carries the user groups.
            return (await relations.CreateAsync(useCaseId, relationDtos.ToCommands(), httpContext.BearerToken(), ct), null);
        }
        catch (NotFoundException notFound)
        {
            return (null, notFound.Message);
        }
    }
}
