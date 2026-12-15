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

/// <summary>Query of <see cref="GetClassesGraphEndpoint"/>.</summary>
public class GetClassesGraphRequest : UseCaseRequest
{
    /// <summary>The classifications whose instances are read; repeat the parameter for several.</summary>
    [QueryParam]
    public List<string> ClassificationIds { get; set; } = [];
}

/// <summary>
/// Gets the instances of some classifications with every relation that touches them.
/// </summary>
public class GetClassesGraphEndpoint(IGraphService graphs, IGraphMapper graphMapper) : Endpoint<GetClassesGraphRequest, Dto.Graph>
{
    /// <inheritdoc/>
    public override void Configure()
    {
        Get("/{useCaseId}/Instances/graph/classes");
        Description(b => b.WithName("GetClassesGraph").WithTags("Instances"));
        Summary(s =>
        {
            s.Summary = "Gets the instances of some classifications with every relation that touches them. Classifications without a right in the use case are left out.";
            s.Responses[StatusCodes.Status200OK] = "The part of the graph made of these classifications.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(GetClassesGraphRequest req, CancellationToken ct)
    {
        var graph = await graphs.GetClassesGraphAsync(RouteUseCase.Parse(req.UseCaseId), req.ClassificationIds, ct);

        await Send.OkAsync(await graphMapper.ToDtoAsync(graph.Instances, graph.Relations, ct), ct);
    }
}
