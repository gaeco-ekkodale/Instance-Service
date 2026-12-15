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

namespace Gaeco.Instance.Api.Endpoints.Relations;

/// <summary>Route parameters of <see cref="DeleteRelationsEndpoint"/>.</summary>
public class DeleteRelationsRequest : InstanceRequest
{
    /// <summary>The version of the instance the client loaded; the stored one when missing.</summary>
    [QueryParam]
    public long? Version { get; set; }
}

/// <summary>
/// Deletes all relations of the instance with the specified id.
/// </summary>
public class DeleteRelationsEndpoint(IRelationService relations) : Endpoint<DeleteRelationsRequest, GraphWriteResponse>
{
    /// <inheritdoc/>
    public override void Configure()
    {
        Delete("/{useCaseId}/Instances/{instanceId}/relations");
        Description(b => b
            .WithName("DeleteRelations")
            .WithTags("Relations")
            .ClearDefaultProduces(StatusCodes.Status200OK, StatusCodes.Status202Accepted)
            .Produces<GraphWriteResponse>(StatusCodes.Status202Accepted)
            .Produces<GraphWriteResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound));
        Summary(s =>
        {
            s.Summary = "Deletes all relations of the instance with the specified id.";
            s.Responses[StatusCodes.Status202Accepted] = "Recorded for the event router, with the event IDs the graph hub names once it is handled.";
            s.Responses[StatusCodes.Status200OK] = "Nothing changed; nothing was recorded.";
            s.Responses[StatusCodes.Status404NotFound] = "No instance with the given id exists.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(DeleteRelationsRequest req, CancellationToken ct)
    {
        // An unknown instance is left to the middleware: a 404 problem document, unlike the
        // plain text 404 of the instance endpoints.
        var result = await relations.DeleteAllAsync(RouteUseCase.Parse(req.UseCaseId), req.InstanceId, req.Version, HttpContext.BearerToken(), ct);

        await Send.WriteResultAsync(result, ct);
    }
}
