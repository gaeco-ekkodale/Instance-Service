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

/// <summary>Query of <see cref="GetFilteredGraphEndpoint"/>.</summary>
public class GetFilteredGraphEndpointRequest : UseCaseRequest
{
    /// <summary>The query used to filter the results.</summary>
    [QueryParam]
    public string? Query { get; set; }
}

/// <summary>A request without a query is rejected with 400 before it reaches the handler.</summary>
public class GetFilteredGraphEndpointRequestValidator : Validator<GetFilteredGraphEndpointRequest>
{
    /// <summary>Requires the query.</summary>
    public GetFilteredGraphEndpointRequestValidator() => RuleFor(r => r.Query).NotEmpty().WithMessage("A query is required.");
}

/// <summary>
/// Gets the graph of all nodes and relations fitting the query.
/// </summary>
public class GetFilteredGraphEndpoint(IGraphService graphs, IGraphMapper graphMapper) : Endpoint<GetFilteredGraphEndpointRequest, Dto.Graph>
{
    /// <inheritdoc/>
    public override void Configure()
    {
        Get("/{useCaseId}/Instances/filteredGraph");
        Description(b => b.WithName("GetFilteredGraph").WithTags("Instances"));
        Summary(s =>
        {
            s.Summary = "Gets the graph of all nodes and relations fitting the query.";
            s.Responses[StatusCodes.Status200OK] = "The graph of basic instance information and relations.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(GetFilteredGraphEndpointRequest req, CancellationToken ct)
    {
        GraphResult graph;
        try
        {
            graph = await graphs.GetFilteredGraphAsync(RouteUseCase.Parse(req.UseCaseId), req.Query!, HttpContext.BearerToken(), ct);
        }
        catch (FormatException invalid)
        {
            ThrowError(r => r.Query, invalid.Message);
            return;
        }

        await Send.OkAsync(await graphMapper.ToDtoAsync(graph.Instances, graph.Relations, ct), ct);
    }
}
