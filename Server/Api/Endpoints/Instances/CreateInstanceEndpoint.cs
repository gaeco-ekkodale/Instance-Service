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
using Gaeco.Instance.Api.Mapping;
using Gaeco.Instance.Api.Services;

namespace Gaeco.Instance.Api.Endpoints.Instances;

/// <summary>Body of <see cref="CreateInstanceEndpoint"/>.</summary>
public class CreateInstanceEndpointRequest : UseCaseRequest
{
    /// <summary>The data to create the node with.</summary>
    [FromBody]
    public Dto.Request.CreateInstance Body { get; set; } = null!;
}

/// <summary>
/// A request whose JSON body is missing (or <c>null</c>) is rejected with 400 before it reaches the
/// handler, instead of failing inside it.
/// </summary>
public class CreateInstanceEndpointRequestValidator : Validator<CreateInstanceEndpointRequest>
{
    /// <summary>Requires the body.</summary>
    public CreateInstanceEndpointRequestValidator() => RuleFor(r => r.Body).NotNull().WithMessage(BodyRequired.Message);
}

/// <summary>
/// Create an instance node with given data.
/// </summary>
public class CreateInstanceEndpoint(IInstanceManagementService instances) : Endpoint<CreateInstanceEndpointRequest, GraphWriteResponse>
{
    /// <inheritdoc/>
    public override void Configure()
    {
        Post("/{useCaseId}/Instances");
        Description(b => b
            .WithName("CreateInstance")
            .WithTags("Instances")
            .ClearDefaultProduces(StatusCodes.Status200OK, StatusCodes.Status202Accepted)
            .Produces<GraphWriteResponse>(StatusCodes.Status202Accepted)
            .Produces<GraphWriteResponse>(StatusCodes.Status200OK));
        Summary(s =>
        {
            s.Summary = "Create an instance node with given data.";
            s.Responses[StatusCodes.Status200OK] = "Nothing changed; nothing was recorded.";
            s.Responses[StatusCodes.Status202Accepted] = "Recorded for the event router, with the event IDs the graph hub names once it is handled.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(CreateInstanceEndpointRequest req, CancellationToken ct)
    {
        // The bearer token carries the user groups.
        var result = await instances.CreateAsync(RouteUseCase.Parse(req.UseCaseId), req.Body.ToCommand(), HttpContext.BearerToken(), ct);

        await Send.WriteResultAsync(result, ct);
    }
}
