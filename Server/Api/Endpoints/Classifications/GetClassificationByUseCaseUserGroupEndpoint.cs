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

/// <summary>Route parameters of <see cref="GetClassificationByUseCaseUserGroupEndpoint"/>.</summary>
public class GetClassificationByUseCaseUserGroupRequest
{
    /// <summary>The useCase to filter by.</summary>
    [RouteParam]
    public string UseCaseId { get; set; } = string.Empty;

    /// <summary>The Id of the classification to be retrieved.</summary>
    [RouteParam]
    public string ClassificationId { get; set; } = string.Empty;
}

/// <summary>
/// An Endpoint to retrieve a classification with properties that the user has access to.
/// </summary>
public class GetClassificationByUseCaseUserGroupEndpoint(IClassificationService classifications)
    : Endpoint<GetClassificationByUseCaseUserGroupRequest, Classification>
{
    /// <inheritdoc/>
    public override void Configure()
    {
        Get("/api/Classifications/usecase/{useCaseId}/classification/{classificationId}");
        Description(b => b
            .WithName("GetClassificationByUseCaseUserGroup")
            .WithTags("Classifications")
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status500InternalServerError));
        Summary(s =>
        {
            s.Summary = "Retrieve classification with properties. Filtered by access rights.";
            s.Description = "An Endpoint to retrieve a classification with properties that the user has access to.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(GetClassificationByUseCaseUserGroupRequest req, CancellationToken ct)
    {
        // A classification that does not exist or is not accessible throws (500), see the service.
        var classification = await classifications.GetClassificationAsync(RouteUseCase.Parse(req.UseCaseId), req.ClassificationId, HttpContext.BearerToken(), ct);

        await Send.OkAsync(classification, ct);
    }
}
