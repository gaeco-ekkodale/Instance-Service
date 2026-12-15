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
using Gaeco.Instance.Api.Services;

namespace Gaeco.Instance.Api.Endpoints.UseCases;

/// <summary>
/// The use cases assigned to the service in which the caller's user groups have any right.
/// </summary>
public class GetUseCasesEndpoint(IUseCaseService useCases) : EndpointWithoutRequest<List<Dto.UseCase>>
{
    /// <inheritdoc/>
    public override void Configure()
    {
        Get("/api/UseCases");
        Description(b => b.WithName("GetUseCases").WithTags("UseCases"));
        Summary(s =>
        {
            s.Summary = "Retrieve the use cases of the caller.";
            s.Description = "The use cases assigned to this app in PlatformConfig in which the user groups of the caller have any right, ordered by name.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(CancellationToken ct)
    {
        var found = await useCases.GetUseCasesAsync(HttpContext.BearerToken(), ct);

        await Send.OkAsync(found, ct);
    }
}
