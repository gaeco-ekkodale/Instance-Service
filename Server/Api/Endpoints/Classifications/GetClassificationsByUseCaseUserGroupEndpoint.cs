// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using FastEndpoints;
using Gaeco.Instance.Api.Services;
using Gaeco.Instance.Domain.Models;

namespace Gaeco.Instance.Api.Endpoints.Classifications;

/// <summary>Route parameters of <see cref="GetClassificationsByUseCaseUserGroupEndpoint"/>.</summary>
public class GetClassificationsByUseCaseUserGroupRequest
{
    /// <summary>The use case to filter by.</summary>
    [RouteParam]
    public string UseCaseId { get; set; } = string.Empty;
}

/// <summary>
/// An Endpoint to retrieve all classifications that the user has access to.
/// </summary>
public class GetClassificationsByUseCaseUserGroupEndpoint(IClassificationService classifications)
    : Endpoint<GetClassificationsByUseCaseUserGroupRequest, ClassificationsListSet>
{
    /// <inheritdoc/>
    public override void Configure()
    {
        Get("/api/Classifications/usecase/{useCaseId}");
        Description(b => b
            .WithName("GetClassificationsByUseCaseUserGroup")
            .WithTags("Classifications")
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status500InternalServerError));
        Summary(s =>
        {
            s.Summary = "Retrieve classifications. Filtered by access rights.";
            s.Description = "An Endpoint to retrieve all classifications that the user has access to.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(GetClassificationsByUseCaseUserGroupRequest req, CancellationToken ct)
    {
        var writable = await classifications.GetWritableClassificationsAsync(RouteUseCase.Parse(req.UseCaseId), HttpContext.BearerToken(), ct);

        await Send.OkAsync(writable, ct);
    }
}
