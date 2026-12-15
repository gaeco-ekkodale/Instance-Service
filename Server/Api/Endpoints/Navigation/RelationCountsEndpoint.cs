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
using Gaeco.Instance.Infrastructure.Exceptions;

namespace Gaeco.Instance.Api.Endpoints.Navigation;

/// <summary>
/// How many elements the caller may read are related to an element, per relation, direction and
/// classification of the other end: the tabs of an element page.
/// </summary>
public class RelationCountsEndpoint(INavigationService navigation) : Endpoint<InstanceRequest, List<RelationCountResult>>
{
    /// <inheritdoc/>
    public override void Configure()
    {
        Get("/{useCaseId}/Navigation/{instanceId}/relationCounts");
        Description(b => b
            .WithName("GetRelationCounts")
            .WithTags("Navigation")
            .Produces<List<RelationCountResult>>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound));
        Summary(s =>
        {
            s.Summary = "Counts the related elements of an element per relation, direction and classification.";
            s.Responses[StatusCodes.Status200OK] = "The counts, with the label of each relation.";
            s.Responses[StatusCodes.Status404NotFound] = "The use case does not hold the element.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(InstanceRequest req, CancellationToken ct)
    {
        try
        {
            await Send.OkAsync([.. await navigation.CountRelationsAsync(RouteUseCase.Parse(req.UseCaseId), req.InstanceId, HttpContext.BearerToken(), ct)], ct);
        }
        catch (NotFoundException notFound)
        {
            await Send.NotFoundMessageAsync(notFound.Message, ct);
        }
    }
}
