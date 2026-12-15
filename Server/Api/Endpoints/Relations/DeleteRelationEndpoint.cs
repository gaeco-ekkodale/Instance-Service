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
using Gaeco.Instance.Api.Dto;
using FluentValidation;
using Gaeco.Instance.Api.Services;

namespace Gaeco.Instance.Api.Endpoints.Relations;

/// <summary>Query of <see cref="DeleteRelationEndpoint"/>.</summary>
public class DeleteRelationRequest : InstanceRequest
{
    /// <summary>The id of the object instance that uses the relation.</summary>
    [QueryParam]
    public string? ObjectId { get; set; }

    /// <summary>The canonical ontology property URI identifying the relation.</summary>
    [QueryParam]
    public string? PredicateUri { get; set; }

    /// <summary>The version of the subject the client loaded; the stored one when missing.</summary>
    [QueryParam]
    public long? SubjectVersion { get; set; }
}

/// <summary>A request without the object or the predicate is rejected with 400 before it reaches the handler.</summary>
public class DeleteRelationRequestValidator : Validator<DeleteRelationRequest>
{
    /// <summary>Requires both.</summary>
    public DeleteRelationRequestValidator()
    {
        RuleFor(r => r.ObjectId).NotEmpty().WithMessage("The ID of the object is required.");
        RuleFor(r => r.PredicateUri).NotEmpty().WithMessage("The predicate URI is required.");
    }
}

/// <summary>
/// Deletes a relation of the two instances with the specified label.
/// Subject - has Relation -> Object
/// </summary>
public class DeleteRelationEndpoint(IRelationService relations) : Endpoint<DeleteRelationRequest, GraphWriteResponse>
{
    /// <inheritdoc/>
    public override void Configure()
    {
        Delete("/{useCaseId}/Instances/{instanceId}/relation");
        Description(b => b
            .WithName("DeleteRelation")
            .WithTags("Relations")
            .ClearDefaultProduces(StatusCodes.Status200OK, StatusCodes.Status202Accepted)
            .Produces<GraphWriteResponse>(StatusCodes.Status202Accepted)
            .Produces<GraphWriteResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound));
        Summary(s =>
        {
            s.Summary = "Deletes a relation of the two instances with the specified label.\nSubject - has Relation -> Object";
            s.Responses[StatusCodes.Status202Accepted] = "Recorded for the event router, with the event IDs the graph hub names once it is handled.";
            s.Responses[StatusCodes.Status200OK] = "Nothing changed; nothing was recorded.";
            s.Responses[StatusCodes.Status404NotFound] = "No instance with the given id exists.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(DeleteRelationRequest req, CancellationToken ct)
    {
        // An unknown subject is left to the middleware: a 404 problem document, unlike the
        // plain text 404 of the instance endpoints.
        var result = await relations.DeleteAsync(
            RouteUseCase.Parse(req.UseCaseId), req.InstanceId, req.ObjectId!, req.PredicateUri!, req.SubjectVersion, HttpContext.BearerToken(), ct);

        await Send.WriteResultAsync(result, ct);
    }
}
