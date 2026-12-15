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
using Gaeco.Instance.Api.Dto.Request;
using Gaeco.Instance.Api.Services;
using Gaeco.Instance.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace Gaeco.Instance.Api.Endpoints.Navigation;

/// <summary>Route and body of the lock endpoints.</summary>
public abstract class LockRequest : UseCaseRequest
{
    /// <summary>The elements.</summary>
    [FromBody]
    public LockTargets Targets { get; set; } = null!;
}

/// <summary>Route and body of <see cref="AcquireLocksEndpoint"/>.</summary>
public class AcquireLocksRequest : LockRequest;

/// <summary>Route and body of <see cref="GetLocksEndpoint"/>.</summary>
public class GetLocksRequest : LockRequest;

/// <summary>Route and body of <see cref="ReleaseLocksEndpoint"/>.</summary>
public class ReleaseLocksRequest : LockRequest;

/// <summary>Rejects a request without its body, or with too many elements, with 400.</summary>
public abstract class LockRequestValidator<TRequest> : Validator<TRequest> where TRequest : LockRequest
{
    /// <summary>The most elements one request is about.</summary>
    public const int MaxInstances = 500;

    /// <summary>Requires the body and caps the number of elements.</summary>
    protected LockRequestValidator()
    {
        RuleFor(r => r.Targets).NotNull().WithMessage(BodyRequired.Message);
        RuleFor(r => r.Targets)
            .Must(targets => targets.InstanceIds.Count <= MaxInstances)
            .WithMessage($"At most {MaxInstances} elements at once.")
            .When(r => r.Targets is not null);
    }
}

/// <summary>Validates <see cref="AcquireLocksRequest"/>.</summary>
public class AcquireLocksRequestValidator : LockRequestValidator<AcquireLocksRequest>;

/// <summary>Validates <see cref="GetLocksRequest"/>.</summary>
public class GetLocksRequestValidator : LockRequestValidator<GetLocksRequest>;

/// <summary>Validates <see cref="ReleaseLocksRequest"/>.</summary>
public class ReleaseLocksRequestValidator : LockRequestValidator<ReleaseLocksRequest>;

/// <summary>Takes or extends the caller's lock on elements while they are edited.</summary>
public class AcquireLocksEndpoint(IInstanceLockService locks) : Endpoint<AcquireLocksRequest, List<LockState>>
{
    /// <inheritdoc/>
    public override void Configure()
    {
        Post("/{useCaseId}/Navigation/locks");
        Description(b => b.WithName("AcquireLocks").WithTags("Navigation").Produces<List<LockState>>(StatusCodes.Status200OK));
        Summary(s =>
        {
            s.Summary = "Takes or extends the caller's lock on elements no one else is editing.";
            s.Responses[StatusCodes.Status200OK] = "The lock of every element after the call; those of others are returned as they are.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(AcquireLocksRequest req, CancellationToken ct) =>
        await Send.OkAsync([.. await locks.AcquireAsync(RouteUseCase.Parse(req.UseCaseId), req.Targets.InstanceIds, HttpContext.BearerToken(), ct)], ct);
}

/// <summary>Reads the active locks among elements.</summary>
public class GetLocksEndpoint(IInstanceLockService locks) : Endpoint<GetLocksRequest, List<LockState>>
{
    /// <inheritdoc/>
    public override void Configure()
    {
        Post("/{useCaseId}/Navigation/locks/query");
        Description(b => b.WithName("GetLocks").WithTags("Navigation").Produces<List<LockState>>(StatusCodes.Status200OK));
        Summary(s =>
        {
            s.Summary = "Reads the active locks among elements.";
            s.Responses[StatusCodes.Status200OK] = "The active locks; elements without one are left out.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(GetLocksRequest req, CancellationToken ct) =>
        await Send.OkAsync([.. await locks.GetAsync(req.Targets.InstanceIds, HttpContext.BearerToken(), ct)], ct);
}

/// <summary>Releases the caller's locks; an admin may release those of others as well.</summary>
public class ReleaseLocksEndpoint(IInstanceLockService locks, IOptions<KeycloakOptions> keycloak) : Endpoint<ReleaseLocksRequest>
{
    /// <inheritdoc/>
    public override void Configure()
    {
        Post("/{useCaseId}/Navigation/locks/release");
        Description(b => b
            .WithName("ReleaseLocks")
            .WithTags("Navigation")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status403Forbidden));
        Summary(s =>
        {
            s.Summary = "Releases the caller's locks; with force, an admin releases those of others too.";
            s.Responses[StatusCodes.Status204NoContent] = "Released.";
            s.Responses[StatusCodes.Status403Forbidden] = "Force was asked for by a caller who is not an admin.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(ReleaseLocksRequest req, CancellationToken ct)
    {
        if (req.Targets.Force && !AdminPolicy.IsAdmin(User, keycloak.Value.ClientId!, keycloak.Value.AdminRole!))
            throw new UnauthorizedAccessException("Only an admin can release the locks of others.");

        await locks.ReleaseAsync(req.Targets.InstanceIds, req.Targets.Force, HttpContext.BearerToken(), ct);
        await Send.NoContentAsync(ct);
    }
}
