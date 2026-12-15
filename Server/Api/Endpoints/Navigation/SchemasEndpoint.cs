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

namespace Gaeco.Instance.Api.Endpoints.Navigation;

/// <summary>Route and body of <see cref="SchemasEndpoint"/>.</summary>
public class SchemasRequest : UseCaseRequest
{
    /// <summary>The classifications to describe.</summary>
    [FromBody]
    public List<string> ClassificationIds { get; set; } = null!;
}

/// <summary>Rejects a request without its body, or with too many classifications, with 400.</summary>
public class SchemasRequestValidator : Validator<SchemasRequest>
{
    /// <summary>Requires the body and caps the number of classifications.</summary>
    public SchemasRequestValidator()
    {
        RuleFor(r => r.ClassificationIds).NotNull().WithMessage(BodyRequired.Message);
        RuleFor(r => r.ClassificationIds)
            .Must(ids => ids.Count <= SchemasEndpoint.MaxClassifications)
            .WithMessage($"At most {SchemasEndpoint.MaxClassifications} classifications are described at once.")
            .When(r => r.ClassificationIds is not null);
    }
}

/// <summary>
/// Describes classifications for lists and editors: the readable properties with type, value list,
/// whether they are required and writable, and whether elements may be created or deleted.
/// </summary>
public class SchemasEndpoint(IClassificationSchemaService schemas) : Endpoint<SchemasRequest, List<ClassificationSchema>>
{
    /// <summary>The most classifications one request describes.</summary>
    public const int MaxClassifications = 100;

    /// <inheritdoc/>
    public override void Configure()
    {
        Post("/{useCaseId}/Navigation/schemas");
        Description(b => b
            .WithName("GetSchemas")
            .WithTags("Navigation")
            .Produces<List<ClassificationSchema>>(StatusCodes.Status200OK));
        Summary(s =>
        {
            s.Summary = "Describes classifications for the lists and editors of the navigation view.";
            s.Responses[StatusCodes.Status200OK] = "The schemas of the classifications the caller may read; the others are left out.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(SchemasRequest req, CancellationToken ct) =>
        await Send.OkAsync(await schemas.GetSchemasAsync(RouteUseCase.Parse(req.UseCaseId), req.ClassificationIds, HttpContext.BearerToken(), ct), ct);
}
