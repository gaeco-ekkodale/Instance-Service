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
using Gaeco.Instance.Infrastructure.Exceptions;

namespace Gaeco.Instance.Api.Endpoints.Navigation;

/// <summary>Route and body of <see cref="BrowseEndpoint"/>.</summary>
public class BrowseRequest : UseCaseRequest
{
    /// <summary>What to list.</summary>
    [FromBody]
    public BrowseQuery Query { get; set; } = null!;
}

/// <summary>Rejects a request without its body with 400.</summary>
public class BrowseRequestValidator : Validator<BrowseRequest>
{
    /// <summary>Requires the body.</summary>
    public BrowseRequestValidator() => RuleFor(r => r.Query).NotNull().WithMessage(BodyRequired.Message);
}

/// <summary>
/// Lists the neighbours of an element along some relations, or every element of classifications,
/// searched, filtered, sorted and paged in the database, with the requested value counts.
/// </summary>
public class BrowseEndpoint(INavigationService navigation) : Endpoint<BrowseRequest, BrowseResult>
{
    /// <inheritdoc/>
    public override void Configure()
    {
        Post("/{useCaseId}/Navigation/browse");
        Description(b => b
            .WithName("Browse")
            .WithTags("Navigation")
            .Produces<BrowseResult>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound));
        Summary(s =>
        {
            s.Summary = "Lists the neighbours of an element or the elements of classifications.";
            s.Responses[StatusCodes.Status200OK] = "One page of the list with the total and the requested value counts.";
            s.Responses[StatusCodes.Status400BadRequest] = "Neither an element with a relation nor classifications are given, or a filter value is invalid.";
            s.Responses[StatusCodes.Status404NotFound] = "The use case does not hold the element.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(BrowseRequest req, CancellationToken ct)
    {
        try
        {
            await Send.OkAsync(await navigation.BrowseAsync(RouteUseCase.Parse(req.UseCaseId), req.Query, HttpContext.BearerToken(), ct), ct);
        }
        catch (NotFoundException notFound)
        {
            await Send.NotFoundMessageAsync(notFound.Message, ct);
        }
        catch (ArgumentException invalid)
        {
            await Send.StringAsync(invalid.Message, StatusCodes.Status400BadRequest, EndpointExtensions.PlainText, ct);
        }
    }
}
