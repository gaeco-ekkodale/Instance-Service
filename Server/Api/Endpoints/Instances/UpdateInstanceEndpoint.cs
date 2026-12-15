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
using FluentValidation;
using Gaeco.Instance.Api.Dto;
using Gaeco.Instance.Api.Services;
using Gaeco.Instance.Infrastructure.Exceptions;

namespace Gaeco.Instance.Api.Endpoints.Instances;

/// <summary>Body of <see cref="UpdateInstanceEndpoint"/>.</summary>
public class UpdateInstanceRequest : InstanceRequest
{
    /// <summary>The data to update the node with.</summary>
    [FromBody]
    public Dto.Request.UpdateInstance Body { get; set; } = null!;
}

/// <summary>
/// A request whose JSON body is missing (or <c>null</c>) is rejected with 400 before it reaches a
/// handler, instead of failing inside it.
/// </summary>
public class UpdateInstanceRequestValidator : Validator<UpdateInstanceRequest>
{
    /// <summary>Requires the body.</summary>
    public UpdateInstanceRequestValidator() => RuleFor(r => r.Body).NotNull().WithMessage(BodyRequired.Message);
}

/// <summary>
/// Update a node by id with given data.
/// </summary>
public class UpdateInstanceEndpoint(IInstanceMetadataService metadata, IInstanceManagementService instances) : Endpoint<UpdateInstanceRequest, GraphWriteResponse>
{
    /// <inheritdoc/>
    public override void Configure()
    {
        Put("/{useCaseId}/Instances/{instanceId}");
        Description(b => b
            .WithName("UpdateInstance")
            .WithTags("Instances")
            .ClearDefaultProduces(StatusCodes.Status200OK, StatusCodes.Status202Accepted)
            .Produces<GraphWriteResponse>(StatusCodes.Status202Accepted)
            .Produces<GraphWriteResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound));
        Summary(s =>
        {
            s.Summary = "Update a node by id with the values that changed, based on the version the client loaded. A conflict is reported on the graph hub.";
            s.Responses[StatusCodes.Status200OK] = "Nothing changed; nothing was recorded.";
            s.Responses[StatusCodes.Status202Accepted] = "Recorded for the event router, with the event IDs the graph hub names once it is handled.";
            s.Responses[StatusCodes.Status404NotFound] = "No instance with the given id exists.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(UpdateInstanceRequest req, CancellationToken ct)
    {
        // Retrieve the bearer token containing the user groups.
        var token = HttpContext.BearerToken();

        // Retrieve the required metadata to filter access rights.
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

        var result = await instances.UpdateAsync(RouteUseCase.Parse(req.UseCaseId), new UpdateInstanceCommand
        {
            Instance = instance.Metadata,
            Name = req.Body.Name,
            Properties = req.Body.Properties,
            BasedOn = req.Body.Version,
        }, token, ct);

        await Send.WriteResultAsync(result, ct);
    }
}
