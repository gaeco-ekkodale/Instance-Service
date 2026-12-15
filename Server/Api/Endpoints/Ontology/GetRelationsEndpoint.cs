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
using Gaeco.Instance.Api.Dto.Ontology;
using Gaeco.Instance.Api.Services;

namespace Gaeco.Instance.Api.Endpoints.Ontology;

/// <summary>Route parameters of <see cref="GetRelationsEndpoint"/>.</summary>
public class GetOntologyRelationsRequest
{
    /// <summary>The passed Id whose relations are to be retrieved.</summary>
    [RouteParam]
    public string ObjectUri { get; set; } = string.Empty;
}

/// <summary>
/// API call to retrieve all relations for a specific Object.
/// </summary>
public class GetRelationsEndpoint(IOntologyRelationService ontologyRelations) : Endpoint<GetOntologyRelationsRequest, List<RelationDTO>>
{
    /// <inheritdoc/>
    public override void Configure()
    {
        Get("/Ontology/{objectUri}");
        Description(b => b
            .WithName("GetRelations")
            .WithTags("Ontology")
            .Produces<string>(StatusCodes.Status400BadRequest, "text/plain"));
        Summary(s =>
        {
            s.Summary = "Get relations";
            s.Description = "Returns all relations involving the passed id as subject or object";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(GetOntologyRelationsRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.ObjectUri))
        {
            await Send.StringAsync("Object URI cannot be null or empty.", StatusCodes.Status400BadRequest, EndpointExtensions.PlainText, ct);
            return;
        }

        var relations = await ontologyRelations.GetRelationsAsync(req.ObjectUri, ct);

        await Send.OkAsync(relations, ct);
    }
}
