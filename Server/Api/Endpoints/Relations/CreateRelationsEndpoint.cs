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
using Gaeco.Instance.Api.Services;

namespace Gaeco.Instance.Api.Endpoints.Relations;

/// <summary>Body of <see cref="CreateRelationsEndpoint"/>.</summary>
public class CreateRelationsRequest : UseCaseRequest
{
    /// <summary>The relations to create.</summary>
    [FromBody]
    public List<Dto.Request.CreateRelation> Relations { get; set; } = null!;
}

/// <summary>
/// A request whose JSON body is missing (or <c>null</c>) or empty, holds no relation where one is
/// expected, or relates an instance to itself, is rejected with 400 before it reaches the handler,
/// instead of failing inside it.
/// </summary>
public class CreateRelationsRequestValidator : Validator<CreateRelationsRequest>
{
    /// <summary>Requires the body and two different ends for every relation.</summary>
    public CreateRelationsRequestValidator()
    {
        RuleFor(r => r.Relations).NotNull().WithMessage(BodyRequired.Message);
        RuleFor(r => r.Relations).NotEmpty().WithMessage("At least one relation is required.").When(r => r.Relations is not null);
        RuleForEach(r => r.Relations).NotNull().WithMessage("A relation is required.");
        RuleForEach(r => r.Relations)
            .Must(relation => relation is null || relation.SubjectId != relation.ObjectId)
            .WithMessage((_, relation) => RelationService.SelfRelationMessage(relation.SubjectId));
    }
}

/// <summary>
/// Create multiple relations between nodes based on triples of subject id, object id and predicate URI.
/// </summary>
public class CreateRelationsEndpoint(IRelationService relations) : Endpoint<CreateRelationsRequest, GraphWriteResponse>
{
    /// <inheritdoc/>
    public override void Configure()
    {
        Post("/{useCaseId}/Instances/relations");
        Description(b => b
            .WithName("CreateRelations")
            .WithTags("Relations")
            .ClearDefaultProduces(StatusCodes.Status200OK, StatusCodes.Status202Accepted)
            .Produces<GraphWriteResponse>(StatusCodes.Status202Accepted)
            .Produces<GraphWriteResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound));
        Summary(s =>
        {
            s.Summary = "Create multiple relations between nodes based on triples of subject id, object id and predicate URI.";
            s.Responses[StatusCodes.Status202Accepted] = "Recorded for the event router, with the event IDs the graph hub names once it is handled.";
            s.Responses[StatusCodes.Status200OK] = "Nothing changed; nothing was recorded.";
            s.Responses[StatusCodes.Status404NotFound] = "A subject or object instance does not exist.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(CreateRelationsRequest req, CancellationToken ct)
    {
        var (result, notFound) = await RelationCommands.CreateAsync(relations, HttpContext, RouteUseCase.Parse(req.UseCaseId), req.Relations, ct);
        if (notFound is not null)
            await Send.NotFoundMessageAsync(notFound, ct);
        else
            await Send.WriteResultAsync(result!, ct);
    }
}
