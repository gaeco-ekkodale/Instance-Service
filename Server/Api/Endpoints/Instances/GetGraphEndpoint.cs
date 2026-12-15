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

/// <summary>Route parameters of <see cref="GetGraphEndpoint"/>.</summary>
public class GetGraphRequest : UseCaseRequest;

/// <summary>
/// Gets the graph of all nodes and relations regarding the use case and user groups.
/// </summary>
public class GetGraphEndpoint(IGraphService graphs, IGraphMapper graphMapper) : Endpoint<GetGraphRequest, Dto.Graph>
{
    /// <inheritdoc/>
    public override void Configure()
    {
        Get("/{useCaseId}/Instances/graph");
        Description(b => b.WithName("GetGraph").WithTags("Instances"));
        Summary(s =>
        {
            s.Summary = "Gets the graph of all nodes and relations regarding the use case and user groups.";
            s.Responses[StatusCodes.Status200OK] = "The graph of basic instance information and relations.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(GetGraphRequest req, CancellationToken ct)
    {
        var graph = await graphs.GetGraphAsync(RouteUseCase.Parse(req.UseCaseId), ct);

        await Send.OkAsync(await graphMapper.ToDtoAsync(graph.Instances, graph.Relations, ct), ct);
    }
}
