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
using Gaeco.Instance.Api.Services;

namespace Gaeco.Instance.Api.Endpoints;

/// <summary>
/// Helpers shared by the endpoints.
/// </summary>
public static class EndpointExtensions
{
    /// <summary>Content type of the plain text error messages (as written by MVC's string formatter before).</summary>
    public const string PlainText = "text/plain; charset=utf-8";

    /// <summary>
    /// The bearer token of the request, without the scheme. The application services read the
    /// caller's user groups from it.
    /// </summary>
    /// <remarks>The scheme is matched without regard to case, as the authentication matches it.</remarks>
    /// <param name="httpContext">The current request.</param>
    public static string BearerToken(this HttpContext httpContext)
    {
        const string Scheme = "Bearer ";
        var authorization = httpContext.Request.Headers.Authorization.ToString();
        return authorization.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase)
            ? authorization[Scheme.Length..].Trim()
            : authorization;
    }

    /// <summary>
    /// Sends a 404 with the message as plain text body, like MVC's <c>NotFound(message)</c> did.
    /// </summary>
    public static Task NotFoundMessageAsync<TRequest, TResponse>(
        this ResponseSender<TRequest, TResponse> send, string message, CancellationToken ct)
        where TRequest : notnull =>
        send.StringAsync(message, StatusCodes.Status404NotFound, PlainText, ct);

    /// <summary>
    /// Answers an edit: 202 with the event IDs once it is recorded, 200 without any when it changed
    /// nothing. The graph hub names the event IDs once the event router handled them.
    /// </summary>
    public static Task WriteResultAsync<TRequest>(
        this ResponseSender<TRequest, GraphWriteResponse> send, GraphWriteResult result, CancellationToken ct)
        where TRequest : notnull =>
        send.ResponseAsync(GraphWriteResponse.From(result),
            result.EventIds.Count > 0 ? StatusCodes.Status202Accepted : StatusCodes.Status200OK, ct);
}
