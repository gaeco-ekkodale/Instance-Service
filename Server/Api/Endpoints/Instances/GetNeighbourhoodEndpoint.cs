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

/// <summary>Route and query of <see cref="GetNeighbourhoodEndpoint"/>.</summary>
public class GetNeighbourhoodRequest : InstanceRequest
{
    /// <summary>The most neighbours returned, <see cref="GetNeighbourhoodEndpoint.DefaultLimit"/> if not given.</summary>
    [QueryParam]
    public int? Limit { get; set; }
}

/// <summary>
/// Gets an instance with its direct neighbours and the relations between it and them.
/// </summary>
public class GetNeighbourhoodEndpoint(IGraphService graphs, IGraphMapper graphMapper) : Endpoint<GetNeighbourhoodRequest, Dto.Neighbourhood>
{
    /// <summary>How many neighbours are returned when the request does not say.</summary>
    public const int DefaultLimit = 200;

    /// <summary>The most neighbours one request returns, whatever it asks for.</summary>
    public const int MaxLimit = 2000;

    /// <inheritdoc/>
    public override void Configure()
    {
        Get("/{useCaseId}/Instances/{instanceId}/neighbourhood");
        Description(b => b.WithName("GetNeighbourhood").WithTags("Instances"));
        Summary(s =>
        {
            s.Summary = "Gets an instance with its direct neighbours, ordered by name, and the relations between it and them.";
            s.Responses[StatusCodes.Status200OK] = "The instance first, then its neighbours, and how many neighbours it has in all.";
            s.Responses[StatusCodes.Status404NotFound] = "The instance is not part of the graph of the use case.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(GetNeighbourhoodRequest req, CancellationToken ct)
    {
        var limit = Math.Clamp(req.Limit ?? DefaultLimit, 0, MaxLimit);
        var neighbourhood = await graphs.GetNeighbourhoodAsync(RouteUseCase.Parse(req.UseCaseId), req.InstanceId, limit, ct);
        if (neighbourhood is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        var graph = await graphMapper.ToDtoAsync(neighbourhood.Instances, neighbourhood.Relations, ct);

        await Send.OkAsync(new Dto.Neighbourhood
        {
            Instances = graph.Instances,
            Relations = graph.Relations,
            NeighbourCount = neighbourhood.NeighbourCount,
        }, ct);
    }
}
