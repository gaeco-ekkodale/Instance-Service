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

namespace Gaeco.Instance.Api.Endpoints.Instances;

/// <summary>Route of <see cref="DeleteInstanceEndpoint"/>; its own type, so that the OpenAPI document describes its parameters.</summary>
public class DeleteInstanceRequest : InstanceRequest;

/// <summary>Route and query of <see cref="RestoreInstanceEndpoint"/>.</summary>
public class RestoreInstanceRequest : InstanceRequest
{
    /// <summary>The version of the archived instance the client loaded; the stored one when missing.</summary>
    [QueryParam]
    public long? Version { get; set; }
}

/// <summary>
/// Deletes an instance with the specified Id (<c>NodeDeleted</c>): for good once no source knows it
/// any more, otherwise only this service's statement and values of it.
/// </summary>
public class DeleteInstanceEndpoint(IInstanceMetadataService metadata, IInstanceManagementService instances)
    : Endpoint<DeleteInstanceRequest, GraphWriteResponse>
{
    /// <inheritdoc/>
    public override void Configure()
    {
        Delete("/{useCaseId}/Instances/{instanceId}");
        Description(b => b
            .WithName("DeleteInstance")
            .WithTags("Instances")
            .ClearDefaultProduces(StatusCodes.Status200OK, StatusCodes.Status202Accepted)
            .Produces<GraphWriteResponse>(StatusCodes.Status202Accepted)
            .Produces<GraphWriteResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound));
        Summary(s =>
        {
            s.Summary = "Deletes an instance with the specified Id (NodeDeleted). The event router deletes it for good, with its relations, once no source knows it any more; while another source, e.g. an import, still does, it stays. OtherSources names the other sources of its values.";
            s.Responses[StatusCodes.Status200OK] = "Nothing changed; nothing was recorded.";
            s.Responses[StatusCodes.Status202Accepted] = "Recorded for the event router, with the event IDs the graph hub names once it is handled.";
            s.Responses[StatusCodes.Status404NotFound] = "No instance with the given id exists.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(DeleteInstanceRequest req, CancellationToken ct)
    {
        var token = HttpContext.BearerToken();

        // The instance as the caller reads it, for its classification and its read-only values.
        InstanceMetadataResult instance;
        try
        {
            instance = await metadata.GetMetadataAsync(RouteUseCase.Parse(req.UseCaseId), req.InstanceId, token, ct);
        }
        catch (NotFoundException notFound)
        {
            await Send.NotFoundMessageAsync(notFound.Message, ct);
            return;
        }

        var result = await instances.DeleteAsync(RouteUseCase.Parse(req.UseCaseId), instance, token, ct);
        await Send.WriteResultAsync(result, ct);
    }
}

/// <summary>
/// Restores an archived instance.
/// </summary>
public class RestoreInstanceEndpoint(IInstanceMetadataService metadata, IInstanceManagementService instances)
    : Endpoint<RestoreInstanceRequest, GraphWriteResponse>
{
    /// <inheritdoc/>
    public override void Configure()
    {
        Post("/{useCaseId}/Instances/{instanceId}/restore");
        Description(b => b
            .WithName("RestoreInstance")
            .WithTags("Instances")
            .ClearDefaultProduces(StatusCodes.Status200OK, StatusCodes.Status202Accepted)
            .Produces<GraphWriteResponse>(StatusCodes.Status202Accepted)
            .Produces<GraphWriteResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound));
        Summary(s =>
        {
            s.Summary = "Restores an archived instance. Only an instance archived through this service can be restored here.";
            s.Responses[StatusCodes.Status200OK] = "Nothing changed; nothing was recorded.";
            s.Responses[StatusCodes.Status202Accepted] = "Recorded for the event router, with the event IDs the graph hub names once it is handled.";
            s.Responses[StatusCodes.Status404NotFound] = "No instance with the given id exists.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(RestoreInstanceRequest req, CancellationToken ct)
    {
        var token = HttpContext.BearerToken();

        InstanceMetadataResult instance;
        try
        {
            instance = await metadata.GetMetadataAsync(RouteUseCase.Parse(req.UseCaseId), req.InstanceId, token, ct);
        }
        catch (NotFoundException notFound)
        {
            await Send.NotFoundMessageAsync(notFound.Message, ct);
            return;
        }

        var result = await instances.RestoreAsync(RouteUseCase.Parse(req.UseCaseId), instance, req.Version, token, ct);
        await Send.WriteResultAsync(result, ct);
    }
}
