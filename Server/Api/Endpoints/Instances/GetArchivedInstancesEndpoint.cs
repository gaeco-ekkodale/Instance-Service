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

namespace Gaeco.Instance.Api.Endpoints.Instances;

/// <summary>Query of <see cref="GetArchivedInstancesEndpoint"/>.</summary>
public class GetArchivedInstancesRequest : UseCaseRequest
{
    /// <summary>The most instances returned, 500 by default.</summary>
    [QueryParam]
    public int? Take { get; set; }
}

/// <summary>
/// The archived instances of a use case, the most recently archived first.
/// </summary>
public class GetArchivedInstancesEndpoint(IGraphService graph, IInstanceMetadataService metadata)
    : Endpoint<GetArchivedInstancesRequest, List<Dto.Metadata>>
{
    private const int DefaultTake = 500;

    /// <inheritdoc/>
    public override void Configure()
    {
        Get("/{useCaseId}/Instances/archived");
        Description(b => b.WithName("GetArchivedInstances").WithTags("Instances"));
        Summary(s =>
        {
            s.Summary = "The archived instances of a use case the caller may read, the most recently archived first.";
            s.Responses[StatusCodes.Status200OK] = "The metadata of the archived instances, with their version.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(GetArchivedInstancesRequest req, CancellationToken ct)
    {
        var archived = await graph.GetArchivedAsync(RouteUseCase.Parse(req.UseCaseId), Math.Clamp(req.Take ?? DefaultTake, 1, 5000), ct);

        // The rights on the values are those of the caller, as for any instance read.
        var instances = await metadata.GetMetadataAsync(RouteUseCase.Parse(req.UseCaseId), archived.Select(instance => instance.Id), HttpContext.BearerToken(), ct);

        await Send.OkAsync(instances.Select(ApiMapper.ToDto).ToList(), ct);
    }
}
