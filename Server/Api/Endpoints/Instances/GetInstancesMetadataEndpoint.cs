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
using Gaeco.Instance.Api.Mapping;
using Gaeco.Instance.Api.Services;

namespace Gaeco.Instance.Api.Endpoints.Instances;

/// <summary>Body of <see cref="GetInstancesMetadataEndpoint"/>.</summary>
public class GetInstancesMetadataEndpointRequest : UseCaseRequest
{
    /// <summary>The ids of the nodes to get metadata from, provided in the request body.</summary>
    [FromBody]
    public List<string> InstanceIds { get; set; } = null!;
}

/// <summary>
/// A request whose JSON body is missing (or <c>null</c>) is rejected with 400 before it reaches the
/// handler, instead of failing inside it.
/// </summary>
public class GetInstancesMetadataEndpointRequestValidator : Validator<GetInstancesMetadataEndpointRequest>
{
    /// <summary>Requires the body.</summary>
    public GetInstancesMetadataEndpointRequestValidator() => RuleFor(r => r.InstanceIds).NotNull().WithMessage(BodyRequired.Message);
}

/// <summary>
/// Get the metadata of multiple Nodes by id.
/// </summary>
public class GetInstancesMetadataEndpoint(IInstanceMetadataService metadata) : Endpoint<GetInstancesMetadataEndpointRequest, List<Dto.Metadata>>
{
    /// <inheritdoc/>
    public override void Configure()
    {
        Post("/{useCaseId}/Instances/metadata");
        Description(b => b.WithName("GetInstancesMetadata").WithTags("Instances"));
        Summary(s =>
        {
            s.Summary = "Get the metadata of multiple Nodes by id.";
            s.Responses[StatusCodes.Status200OK] = "The metadata of the nodes inside a enumerable.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(GetInstancesMetadataEndpointRequest req, CancellationToken ct)
    {
        // The bearer token carries the user groups.
        var instances = await metadata.GetMetadataAsync(RouteUseCase.Parse(req.UseCaseId), req.InstanceIds, HttpContext.BearerToken(), ct);

        await Send.OkAsync(instances.Select(ApiMapper.ToDto).ToList(), ct);
    }
}
