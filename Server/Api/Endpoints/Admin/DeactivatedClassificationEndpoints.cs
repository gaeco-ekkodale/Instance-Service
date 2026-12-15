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
using Gaeco.Instance.Api.Authorization;
using Gaeco.Instance.Api.Services;

namespace Gaeco.Instance.Api.Endpoints.Admin;

/// <summary>
/// The deactivated classifications, those no guideline defines any more, with their number of
/// instances.
/// </summary>
public class GetDeactivatedClassificationsEndpoint(IDeactivatedInstanceService deactivated)
    : EndpointWithoutRequest<IReadOnlyList<DeactivatedClassificationSummary>>
{
    /// <inheritdoc/>
    public override void Configure()
    {
        Get("/api/admin/deactivated-classifications");
        Policies(AdminPolicy.Name);
        Description(b => b.WithName("GetDeactivatedClassifications").WithTags("Admin"));
        Summary(s =>
        {
            s.Summary = "Lists the classifications no guideline defines any more, with their number of instances.";
            s.Description = "Their instances are kept, but hidden and no longer announced, until a guideline defines the classification again or an admin purges them.";
            s.Responses[StatusCodes.Status200OK] = "The deactivated classifications, ordered by identifier.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(CancellationToken ct) =>
        await Send.OkAsync(await deactivated.ListAsync(ct), ct);
}

/// <summary>Query of <see cref="PurgeDeactivatedInstancesEndpoint"/>.</summary>
public class PurgeDeactivatedInstancesRequest
{
    /// <summary>The identifier of the deactivated classification.</summary>
    [QueryParam]
    public string? ClassificationId { get; set; }
}

/// <summary>Requires the classification.</summary>
public class PurgeDeactivatedInstancesRequestValidator : Validator<PurgeDeactivatedInstancesRequest>
{
    /// <summary>Requires the classification.</summary>
    public PurgeDeactivatedInstancesRequestValidator() =>
        RuleFor(r => r.ClassificationId).NotEmpty().WithMessage("The classificationId of a deactivated classification is required.");
}

/// <summary>
/// Deletes the instances of one deactivated classification for good.
/// </summary>
public class PurgeDeactivatedInstancesEndpoint(IDeactivatedInstanceService deactivated)
    : Endpoint<PurgeDeactivatedInstancesRequest, PurgeResult>
{
    /// <inheritdoc/>
    public override void Configure()
    {
        Delete("/api/admin/deactivated-classifications/instances");
        Policies(AdminPolicy.Name);
        Description(b => b
            .WithName("PurgeDeactivatedInstances")
            .WithTags("Admin")
            .Produces(StatusCodes.Status404NotFound));
        Summary(s =>
        {
            s.Summary = "Deletes the instances of a deactivated classification for good.";
            s.Description = "Vertices with their relations and the stored values are deleted. Nothing is published: each instance was announced as deleted when it was deactivated. The classification stays deactivated.";
            s.Responses[StatusCodes.Status200OK] = "What was deleted.";
            s.Responses[StatusCodes.Status404NotFound] = "The classification is not deactivated.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(PurgeDeactivatedInstancesRequest req, CancellationToken ct)
    {
        var purged = await deactivated.PurgeAsync(req.ClassificationId!, ct);
        if (purged is null)
        {
            await Send.NotFoundMessageAsync($"Classification {req.ClassificationId} is not deactivated.", ct);
            return;
        }

        await Send.OkAsync(purged, ct);
    }
}

/// <summary>
/// Deletes the instances of every deactivated classification for good.
/// </summary>
public class PurgeAllDeactivatedInstancesEndpoint(IDeactivatedInstanceService deactivated) : EndpointWithoutRequest<PurgeResult>
{
    /// <inheritdoc/>
    public override void Configure()
    {
        Delete("/api/admin/deactivated-classifications/instances/all");
        Policies(AdminPolicy.Name);
        Description(b => b.WithName("PurgeAllDeactivatedInstances").WithTags("Admin"));
        Summary(s =>
        {
            s.Summary = "Deletes the instances of every deactivated classification for good.";
            s.Description = "As the purge of one classification, for all of them.";
            s.Responses[StatusCodes.Status200OK] = "What was deleted.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(CancellationToken ct) =>
        await Send.OkAsync(await deactivated.PurgeAllAsync(ct), ct);
}
