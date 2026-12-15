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

/// <summary>Body of <see cref="GetInstanceCardsEndpoint"/>.</summary>
public class GetInstanceCardsRequest : UseCaseRequest
{
    /// <summary>The IDs of the instances whose cards are read, provided in the request body.</summary>
    [FromBody]
    public List<string> InstanceIds { get; set; } = null!;
}

/// <summary>
/// A request without its body, or with more IDs than <see cref="GetInstanceCardsEndpoint.MaxInstanceIds"/>,
/// is rejected with 400 before it reaches the handler.
/// </summary>
public class GetInstanceCardsRequestValidator : Validator<GetInstanceCardsRequest>
{
    /// <summary>Requires the body and caps the number of IDs.</summary>
    public GetInstanceCardsRequestValidator()
    {
        RuleFor(r => r.InstanceIds).NotNull().WithMessage(BodyRequired.Message);
        RuleFor(r => r.InstanceIds)
            .Must(ids => ids.Count <= GetInstanceCardsEndpoint.MaxInstanceIds)
            .WithMessage($"At most {GetInstanceCardsEndpoint.MaxInstanceIds} cards are read at once.")
            .When(r => r.InstanceIds is not null);
    }
}

/// <summary>
/// Gets what the cards of some instances show: a few values and how much is filled in. What the
/// graph reads for the cards in view, far less than their metadata with every property.
/// </summary>
public class GetInstanceCardsEndpoint(IInstanceMetadataService metadata) : Endpoint<GetInstanceCardsRequest, List<Dto.InstanceCard>>
{
    /// <summary>The most cards one request reads.</summary>
    public const int MaxInstanceIds = 200;

    /// <inheritdoc/>
    public override void Configure()
    {
        Post("/{useCaseId}/Instances/cards");
        Description(b => b.WithName("GetInstanceCards").WithTags("Instances"));
        Summary(s =>
        {
            s.Summary = $"Gets the cards of the given instances, at most {MaxInstanceIds}: a few values and how much is filled in. Instances without metadata, and those the caller may not read, are left out.";
            s.Responses[StatusCodes.Status200OK] = "The cards of the instances.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(GetInstanceCardsRequest req, CancellationToken ct)
    {
        // The bearer token carries the user groups.
        var instances = await metadata.GetMetadataAsync(RouteUseCase.Parse(req.UseCaseId), req.InstanceIds, HttpContext.BearerToken(), ct);

        await Send.OkAsync(instances.Select(InstanceCardMapper.ToCard).ToList(), ct);
    }
}
