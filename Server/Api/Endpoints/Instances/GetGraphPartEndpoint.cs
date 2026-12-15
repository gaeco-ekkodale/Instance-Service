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

/// <summary>Body of <see cref="GetGraphPartEndpoint"/>.</summary>
public class GetGraphPartRequest : UseCaseRequest
{
    /// <summary>The IDs of the instances to read, provided in the request body.</summary>
    [FromBody]
    public List<string> InstanceIds { get; set; } = null!;
}

/// <summary>
/// A request without its body, or with more IDs than <see cref="GetGraphPartEndpoint.MaxInstanceIds"/>,
/// is rejected with 400 before it reaches the handler.
/// </summary>
public class GetGraphPartRequestValidator : Validator<GetGraphPartRequest>
{
    /// <summary>Requires the body and caps the number of IDs.</summary>
    public GetGraphPartRequestValidator()
    {
        RuleFor(r => r.InstanceIds).NotNull().WithMessage(BodyRequired.Message);
        RuleFor(r => r.InstanceIds)
            .Must(ids => ids.Count <= GetGraphPartEndpoint.MaxInstanceIds)
            .WithMessage($"At most {GetGraphPartEndpoint.MaxInstanceIds} instance IDs are read at once.")
            .When(r => r.InstanceIds is not null);
    }
}

/// <summary>
/// Gets some instances of the graph with every relation that touches them, filtered by the access
/// rights of the use case like the whole graph. What a client reads after a change was announced
/// with the IDs it touched, instead of the whole graph.
/// </summary>
public class GetGraphPartEndpoint(IGraphService graphs, IGraphMapper graphMapper) : Endpoint<GetGraphPartRequest, Dto.Graph>
{
    /// <summary>The most instance IDs one request reads.</summary>
    public const int MaxInstanceIds = 1000;

    /// <inheritdoc/>
    public override void Configure()
    {
        Post("/{useCaseId}/Instances/graph/part");
        Description(b => b.WithName("GetGraphPart").WithTags("Instances"));
        Summary(s =>
        {
            s.Summary = $"Gets the given instances with every relation that touches them, at most {MaxInstanceIds} IDs. Instances that do not exist or have no right in the use case are left out.";
            s.Responses[StatusCodes.Status200OK] = "The part of the graph made of these instances, in the shape of the whole graph.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(GetGraphPartRequest req, CancellationToken ct)
    {
        var graph = await graphs.GetGraphPartAsync(RouteUseCase.Parse(req.UseCaseId), req.InstanceIds, ct);

        await Send.OkAsync(await graphMapper.ToDtoAsync(graph.Instances, graph.Relations, ct), ct);
    }
}
