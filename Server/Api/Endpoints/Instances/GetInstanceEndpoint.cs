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
using Gaeco.Instance.Api.Mapping;
using Gaeco.Instance.Api.Services;
using Gaeco.Instance.Infrastructure.Exceptions;

namespace Gaeco.Instance.Api.Endpoints.Instances;

/// <summary>Route parameters of <see cref="GetInstanceEndpoint"/>.</summary>
public class GetInstanceRequest : InstanceRequest;

/// <summary>
/// Get the metadata of a node by id.
/// </summary>
public class GetInstanceEndpoint(IInstanceMetadataService metadata) : Endpoint<GetInstanceRequest, Dto.Metadata>
{
    /// <inheritdoc/>
    public override void Configure()
    {
        Get("/{useCaseId}/Instances/{instanceId}");
        Description(b => b
            .WithName("GetInstance")
            .WithTags("Instances")
            .Produces(StatusCodes.Status404NotFound));
        Summary(s =>
        {
            s.Summary = "Get the metadata of a node by id.";
            s.Responses[StatusCodes.Status200OK] = "The metadata of the node.";
            s.Responses[StatusCodes.Status404NotFound] = "No instance with the given id exists.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(GetInstanceRequest req, CancellationToken ct)
    {
        InstanceMetadataResult instance;
        try
        {
            // The bearer token carries the user groups.
            instance = await metadata.GetMetadataAsync(RouteUseCase.Parse(req.UseCaseId), req.InstanceId, HttpContext.BearerToken(), ct);
        }
        catch (NotFoundException notFound)
        {
            await Send.NotFoundMessageAsync(notFound.Message, ct);
            return;
        }

        await Send.OkAsync(instance.ToDto(), ct);
    }
}
