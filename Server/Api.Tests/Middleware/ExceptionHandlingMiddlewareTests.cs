// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Api.Middleware;
using Gaeco.Instance.Infrastructure.Exceptions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace Gaeco.Instance.Api.Tests.Middleware;

public class ExceptionHandlingMiddlewareTests
{
    [Fact]
    public async Task ClientAbort_IsNotTurnedIntoServerError()
    {
        using var aborted = new CancellationTokenSource();
        await aborted.CancelAsync();
        var context = new DefaultHttpContext { RequestAborted = aborted.Token };
        var middleware = new ExceptionHandlingMiddleware(
            ctx => throw new OperationCanceledException(ctx.RequestAborted),
            NullLogger<ExceptionHandlingMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        context.Response.StatusCode.ShouldBe(499);
    }

    [Fact]
    public async Task CancellationWithoutClientAbort_IsStillAServerError()
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        var middleware = new ExceptionHandlingMiddleware(
            _ => throw new OperationCanceledException(),
            NullLogger<ExceptionHandlingMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        context.Response.StatusCode.ShouldBe(StatusCodes.Status500InternalServerError);
    }

    [Fact]
    public async Task NotFound_IsA404ProblemDocument_WithItsMessage()
    {
        var (status, body) = await InvokeAsync(new NotFoundException(typeof(object), "x"));

        status.ShouldBe(StatusCodes.Status404NotFound);
        body.ShouldBe("""{"title":"Not Found","status":404,"detail":"Entity of type Object with id x not found"}""");
    }

    [Fact]
    public async Task NotFound_IsFoundBehindAWrappingException()
    {
        var (status, _) = await InvokeAsync(new InvalidOperationException("wrapped", new NotFoundException(typeof(object), "x")));

        status.ShouldBe(StatusCodes.Status404NotFound);
    }

    [Fact]
    public async Task ARefusedAccess_IsA403ProblemDocument_WithItsMessage()
    {
        var (status, body) = await InvokeAsync(new UnauthorizedAccessException("You may not."));

        status.ShouldBe(StatusCodes.Status403Forbidden);
        body.ShouldBe("""{"title":"Forbidden","status":403,"detail":"You may not."}""");
    }

    [Fact]
    public async Task AnyOtherException_IsA500_WithoutDetails()
    {
        var (status, body) = await InvokeAsync(new InvalidOperationException("secret detail"));

        status.ShouldBe(StatusCodes.Status500InternalServerError);
        body.ShouldBe("""{"title":"An unexpected error occurred.","status":500}""");
    }

    private static async Task<(int Status, string Body)> InvokeAsync(Exception exception)
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        var middleware = new ExceptionHandlingMiddleware(_ => throw exception, NullLogger<ExceptionHandlingMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        context.Response.Body.Position = 0;
        return (context.Response.StatusCode, await new StreamReader(context.Response.Body).ReadToEndAsync());
    }
}
