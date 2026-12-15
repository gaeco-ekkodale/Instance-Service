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
using Gaeco.Instance.Api.Messaging;
using Gaeco.Instance.Api.Options;
using Microsoft.Extensions.Options;

namespace Gaeco.Instance.Api.Endpoints;

/// <summary>
/// Refuses every request whose route names a use case (<c>{useCaseId}</c>) not assigned to the service
/// (<see cref="IAssignedUseCases"/>) with a 403, before the endpoint does anything: the event router
/// would reject its changes, and the service does not read the use case's state topic.
/// </summary>
public sealed class AssignedUseCaseCheck : IGlobalPreProcessor
{
    /// <summary>The route parameter of the use case.</summary>
    private const string UseCaseIdParameter = "useCaseId";

    /// <inheritdoc />
    public async Task PreProcessAsync(IPreProcessorContext context, CancellationToken ct)
    {
        if (context.HttpContext.GetRouteValue(UseCaseIdParameter) is not string useCaseId)
            return;

        var services = context.HttpContext.RequestServices;
        var assigned = await services.GetRequiredService<IAssignedUseCases>().GetAsync(ct);
        if (assigned.Contains(RouteUseCase.Parse(useCaseId)))
            return;

        // The middleware answers it as a 403 problem document.
        var module = services.GetRequiredService<IOptions<KafkaOptions>>().Value.Module;
        throw new UnauthorizedAccessException(
            $"App {module} is not assigned to use case {useCaseId}. An admin assigns use cases to the app in PlatformConfig.");
    }
}
