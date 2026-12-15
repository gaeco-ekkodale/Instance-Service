// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Api.Services;
using Gaeco.Instance.Infrastructure.Exceptions;
using Microsoft.AspNetCore.Mvc;

namespace Gaeco.Instance.Api.Middleware;

/// <summary>
/// Catches exceptions that escape the endpoints and converts them into a sanitized
/// <see cref="ProblemDetails"/> response, so that no caller ever sees a raw .NET stack trace
/// or internal file path, regardless of <c>ASPNETCORE_ENVIRONMENT</c>.
/// </summary>
public class ExceptionHandlingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ExceptionHandlingMiddleware> _logger;

    public ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // The client went away (navigation, closed tab). The endpoints pass the request's
            // cancellation token down, so this is expected and not a server error.
            _logger.LogDebug("Request aborted by the client: {Method} {Path}", context.Request.Method, context.Request.Path);

            if (!context.Response.HasStarted)
            {
                context.Response.StatusCode = 499;
            }
        }
        catch (InstanceLockedException locked) when (!context.Response.HasStarted)
        {
            // Said with who edits the element until when, so the client can name them.
            await WriteProblemAsync(context, new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Locked",
                Detail = locked.Message,
                Extensions =
                {
                    ["userName"] = locked.Lock.UserName,
                    ["expiresAt"] = locked.Lock.ExpiresAt,
                },
            });
        }
        catch (UnauthorizedAccessException refused)
        {
            // The services refuse what the caller's rights do not cover, with a message meant for them.
            _logger.LogInformation("Refused {Method} {Path}: {Reason}", context.Request.Method, context.Request.Path, refused.Message);

            if (context.Response.HasStarted)
            {
                throw;
            }

            await WriteProblemAsync(context, new ProblemDetails
            {
                Status = StatusCodes.Status403Forbidden,
                Title = "Forbidden",
                Detail = refused.Message
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled exception while processing {Method} {Path}", context.Request.Method, context.Request.Path);

            if (context.Response.HasStarted)
            {
                throw;
            }

            var notFound = Unwrap<NotFoundException>(ex);

            await WriteProblemAsync(context, notFound != null
                ? new ProblemDetails
                {
                    Status = StatusCodes.Status404NotFound,
                    Title = "Not Found",
                    Detail = notFound.Message
                }
                : new ProblemDetails
                {
                    Status = StatusCodes.Status500InternalServerError,
                    Title = "An unexpected error occurred."
                });
        }
    }

    private static async Task WriteProblemAsync(HttpContext context, ProblemDetails problem)
    {
        context.Response.Clear();
        context.Response.StatusCode = problem.Status!.Value;
        context.Response.ContentType = "application/problem+json";
        await context.Response.WriteAsJsonAsync(problem);
    }

    /// <summary>
    /// Walks the exception's <see cref="Exception.InnerException"/> chain looking for an exception
    /// of type <typeparamref name="TException"/>: a service may wrap the original exception (the
    /// classification service, for example, wraps unexpected errors in an
    /// <see cref="InvalidOperationException"/>).
    /// </summary>
    private static TException? Unwrap<TException>(Exception exception) where TException : Exception
    {
        for (var current = exception; current != null; current = current.InnerException)
        {
            if (current is TException match)
                return match;
        }

        return null;
    }
}
