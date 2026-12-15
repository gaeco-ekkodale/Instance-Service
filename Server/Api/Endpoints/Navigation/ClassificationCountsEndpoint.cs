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
using Gaeco.Instance.Api.Dto;
using Gaeco.Instance.Api.Services;

namespace Gaeco.Instance.Api.Endpoints.Navigation;

/// <summary>
/// The number of elements of each classification the caller may read in the use case: the start
/// page of the navigation view.
/// </summary>
public class ClassificationCountsEndpoint(INavigationService navigation) : Endpoint<UseCaseRequest, List<ClassificationCount>>
{
    /// <inheritdoc/>
    public override void Configure()
    {
        Get("/{useCaseId}/Navigation/classificationCounts");
        Description(b => b
            .WithName("GetClassificationCounts")
            .WithTags("Navigation")
            .Produces<List<ClassificationCount>>(StatusCodes.Status200OK));
        Summary(s =>
        {
            s.Summary = "Counts the elements of each classification the caller may read.";
            s.Responses[StatusCodes.Status200OK] = "Per readable classification its name, guideline and the number of its active elements.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(UseCaseRequest req, CancellationToken ct) =>
        await Send.OkAsync([.. await navigation.CountClassificationsAsync(RouteUseCase.Parse(req.UseCaseId), HttpContext.BearerToken(), ct)], ct);
}
