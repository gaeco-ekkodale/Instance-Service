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

namespace Gaeco.Instance.Api.Endpoints;

/// <summary>Requests addressing a use case: <c>/{useCaseId}/Instances/...</c>.</summary>
public class UseCaseRequest
{
    /// <summary>The id of the use case, bound from the route only.</summary>
    [RouteParam]
    public string UseCaseId { get; set; } = string.Empty;
}

/// <summary>Requests addressing one instance of a use case: <c>/{useCaseId}/Instances/{instanceId}</c>.</summary>
public class InstanceRequest : UseCaseRequest
{
    /// <summary>The id of the instance, bound from the route only.</summary>
    [RouteParam]
    public string InstanceId { get; set; } = string.Empty;
}

/// <summary>The use case a route names.</summary>
internal static class RouteUseCase
{
    /// <summary>
    /// The use case id of a route. A value that is not a GUID names no use case and reads as
    /// <see cref="Guid.Empty"/>, which no use case has, so it is answered like any unknown use case.
    /// </summary>
    public static Guid Parse(string? useCaseId) => Guid.TryParse(useCaseId, out var id) ? id : Guid.Empty;
}

/// <summary>The message of the 400 answered to a request without its body.</summary>
internal static class BodyRequired
{
    public const string Message = "A non-empty request body is required.";
}
