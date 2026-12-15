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

/// <summary>Route parameters of <see cref="GetGraphOverviewEndpoint"/>.</summary>
public class GetGraphOverviewRequest : UseCaseRequest;

/// <summary>
/// Gets the overview of the graph of a use case: its classifications with their number of
/// instances, and the relations between them counted per predicate.
/// </summary>
public class GetGraphOverviewEndpoint(IGraphService graphs, IGraphMapper graphMapper) : Endpoint<GetGraphOverviewRequest, Dto.GraphOverview>
{
    /// <inheritdoc/>
    public override void Configure()
    {
        Get("/{useCaseId}/Instances/graph/overview");
        Description(b => b.WithName("GetGraphOverview").WithTags("Instances"));
        Summary(s =>
        {
            s.Summary = "Gets the classifications of the graph with their number of instances, and the relations between them counted per predicate.";
            s.Responses[StatusCodes.Status200OK] = "The overview of the graph.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(GetGraphOverviewRequest req, CancellationToken ct)
    {
        var overview = await graphs.GetOverviewAsync(RouteUseCase.Parse(req.UseCaseId), ct);

        await Send.OkAsync(await graphMapper.ToDtoAsync(overview, ct), ct);
    }
}
