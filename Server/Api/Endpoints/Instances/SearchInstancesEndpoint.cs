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

/// <summary>Query of <see cref="SearchInstancesEndpoint"/>.</summary>
public class SearchInstancesRequest : UseCaseRequest
{
    /// <summary>The text the name contains, or the ID.</summary>
    [QueryParam]
    public string? Text { get; set; }

    /// <summary>The most instances returned, <see cref="SearchInstancesEndpoint.DefaultTake"/> if not given.</summary>
    [QueryParam]
    public int? Take { get; set; }
}

/// <summary>
/// Finds the instances of a use case by name or ID.
/// </summary>
public class SearchInstancesEndpoint(IGraphService graphs, IGraphMapper graphMapper) : Endpoint<SearchInstancesRequest, Dto.Graph>
{
    /// <summary>How many instances are returned when the request does not say.</summary>
    public const int DefaultTake = 20;

    /// <summary>The most instances one request returns, whatever it asks for.</summary>
    public const int MaxTake = 100;

    /// <inheritdoc/>
    public override void Configure()
    {
        Get("/{useCaseId}/Instances/graph/search");
        Description(b => b.WithName("SearchInstances").WithTags("Instances"));
        Summary(s =>
        {
            s.Summary = "Finds the instances whose name contains the text, case insensitive, or whose ID is the text, ordered by name.";
            s.Responses[StatusCodes.Status200OK] = "The instances found, without relations.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(SearchInstancesRequest req, CancellationToken ct)
    {
        var take = Math.Clamp(req.Take ?? DefaultTake, 1, MaxTake);
        var found = await graphs.SearchAsync(RouteUseCase.Parse(req.UseCaseId), req.Text ?? string.Empty, take, ct);

        await Send.OkAsync(await graphMapper.ToDtoAsync(found.Instances, found.Relations, ct), ct);
    }
}
