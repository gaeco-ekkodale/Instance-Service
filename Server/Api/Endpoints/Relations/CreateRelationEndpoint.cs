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

/// <summary>Body of <see cref="CreateRelationEndpoint"/>.</summary>
public class CreateRelationRequest : UseCaseRequest
{
    /// <summary>The relation to create, identified by the subject id, the object id and the canonical ontology property URI.</summary>
    [FromBody]
    public Dto.Request.CreateRelation Body { get; set; } = null!;
}

/// <summary>
/// A request whose JSON body is missing (or <c>null</c>), or that relates an instance to itself, is
/// rejected with 400 before it reaches the handler, instead of failing inside it.
/// </summary>
public class CreateRelationRequestValidator : Validator<CreateRelationRequest>
{
    /// <summary>Requires the body and two different ends.</summary>
    public CreateRelationRequestValidator()
    {
        RuleFor(r => r.Body).NotNull().WithMessage(BodyRequired.Message);
        RuleFor(r => r.Body)
            .Must(relation => relation.SubjectId != relation.ObjectId)
            .WithMessage(r => RelationService.SelfRelationMessage(r.Body.SubjectId))
            .When(r => r.Body is not null);
    }
}

/// <summary>
/// Create a single relation between two nodes.
/// Subject - has Relation -> Object
/// </summary>
public class CreateRelationEndpoint(IRelationService relations) : Endpoint<CreateRelationRequest, GraphWriteResponse>
{
    /// <inheritdoc/>
    public override void Configure()
    {
        Post("/{useCaseId}/Instances/relation");
        Description(b => b
            .WithName("CreateRelation")
            .WithTags("Relations")
            .ClearDefaultProduces(StatusCodes.Status200OK, StatusCodes.Status202Accepted)
            .Produces<GraphWriteResponse>(StatusCodes.Status202Accepted)
            .Produces<GraphWriteResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound));
        Summary(s =>
        {
            s.Summary = "Create a single relation between two nodes.\nSubject - has Relation -> Object";
            s.Responses[StatusCodes.Status202Accepted] = "Recorded for the event router, with the event IDs the graph hub names once it is handled.";
            s.Responses[StatusCodes.Status200OK] = "Nothing changed; nothing was recorded.";
            s.Responses[StatusCodes.Status404NotFound] = "The subject or object instance does not exist.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(CreateRelationRequest req, CancellationToken ct)
    {
        var (result, notFound) = await RelationCommands.CreateAsync(relations, HttpContext, RouteUseCase.Parse(req.UseCaseId), [req.Body], ct);
        if (notFound is not null)
            await Send.NotFoundMessageAsync(notFound, ct);
        else
            await Send.WriteResultAsync(result!, ct);
    }
}
