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
using Gaeco.Instance.Api.Dto;
using Gaeco.Instance.Api.Dto.Request;
using Gaeco.Instance.Api.Mapping;
using Gaeco.Instance.Api.Services;

namespace Gaeco.Instance.Api.Endpoints.Relations;

/// <summary>Route and body of <see cref="ApplyRelationChangesEndpoint"/>.</summary>
public class ApplyRelationChangesRequest : UseCaseRequest
{
    /// <summary>The changes.</summary>
    [FromBody]
    public RelationChanges Changes { get; set; } = null!;
}

/// <summary>Rejects a request without its body, or with too many changes, with 400.</summary>
public class ApplyRelationChangesRequestValidator : Validator<ApplyRelationChangesRequest>
{
    /// <summary>Requires the body and caps the number of changes.</summary>
    public ApplyRelationChangesRequestValidator()
    {
        RuleFor(r => r.Changes).NotNull().WithMessage(BodyRequired.Message);
        RuleFor(r => r.Changes)
            .Must(changes => changes.Remove.Count + changes.Create.Count <= ApplyRelationChangesEndpoint.MaxChanges)
            .WithMessage($"At most {ApplyRelationChangesEndpoint.MaxChanges} relations are changed at once.")
            .When(r => r.Changes is not null);
    }
}

/// <summary>
/// Removes and creates relations as one change batch, with an outcome per relation: what the
/// caller may change is sent, the rest is named with the reason.
/// </summary>
public class ApplyRelationChangesEndpoint(IRelationService relations) : Endpoint<ApplyRelationChangesRequest, RelationChangesResult>
{
    /// <summary>The most relations one request changes.</summary>
    public const int MaxChanges = 500;

    /// <inheritdoc/>
    public override void Configure()
    {
        Post("/{useCaseId}/Instances/relations/changes");
        Description(b => b
            .WithName("ApplyRelationChanges")
            .WithTags("Relations")
            .ClearDefaultProduces(StatusCodes.Status200OK, StatusCodes.Status202Accepted)
            .Produces<RelationChangesResult>(StatusCodes.Status202Accepted)
            .Produces<RelationChangesResult>(StatusCodes.Status200OK));
        Summary(s =>
        {
            s.Summary = "Removes and creates relations together, with an outcome per relation.";
            s.Responses[StatusCodes.Status202Accepted] = "Recorded for the event router as one batch; the outcomes name what was skipped.";
            s.Responses[StatusCodes.Status200OK] = "Every change was skipped; nothing was recorded.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(ApplyRelationChangesRequest req, CancellationToken ct)
    {
        var (outcomes, result) = await relations.ApplyAsync(
            RouteUseCase.Parse(req.UseCaseId), req.Changes.Remove.ToCommands(), req.Changes.Create.ToCommands(), HttpContext.BearerToken(), ct);

        var response = new RelationChangesResult
        {
            EventId = result.EventIds.FirstOrDefault(),
            EventIds = [.. result.EventIds],
            Relations = [.. outcomes],
        };
        await Send.ResponseAsync(response, result.EventIds.Count > 0 ? StatusCodes.Status202Accepted : StatusCodes.Status200OK, ct);
    }
}
