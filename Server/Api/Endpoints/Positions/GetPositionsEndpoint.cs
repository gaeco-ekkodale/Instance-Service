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

namespace Gaeco.Instance.Api.Endpoints.Positions;

/// <summary>Route and query of <see cref="GetPositionsEndpoint"/>.</summary>
public class GetPositionsRequest : BoardRequest
{
    /// <summary>The sequence the caller holds: only places set after it are read. 0 or none for all.</summary>
    [QueryParam]
    public long? Since { get; set; }
}

/// <summary>Rejects a malformed board name with 400.</summary>
public class GetPositionsRequestValidator : Validator<GetPositionsRequest>
{
    /// <summary>Checks the board and the sequence.</summary>
    public GetPositionsRequestValidator()
    {
        RuleFor(r => r.Board).Matches(PositionLimits.BoardPattern);
        RuleFor(r => r.Since).GreaterThanOrEqualTo(0);
    }
}

/// <summary>
/// Gets where the nodes of a use case lie on one of its boards, or those placed since a sequence.
/// </summary>
public class GetPositionsEndpoint(INodePositionService positions) : Endpoint<GetPositionsRequest, BoardPositions>
{
    /// <inheritdoc/>
    public override void Configure()
    {
        Get("/{useCaseId}/Instances/graph/positions/{board}");
        Description(b => b
            .WithName("GetPositions")
            .WithTags("Instances")
            .Produces(StatusCodes.Status403Forbidden));
        Summary(s =>
        {
            s.Summary = "Gets where the nodes lie on a board of the use case: all of them, or those placed after the given sequence.";
            s.Responses[StatusCodes.Status200OK] = "The places as columns, the sequence of the board and whether the caller may place nodes.";
            s.Responses[StatusCodes.Status403Forbidden] = "The caller has no right in the use case.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(GetPositionsRequest req, CancellationToken ct)
    {
        BoardRead read;
        try
        {
            read = await positions.ReadAsync(RouteUseCase.Parse(req.UseCaseId), req.Board, req.Since ?? 0, HttpContext.BearerToken(), ct);
        }
        catch (UnauthorizedAccessException)
        {
            await Send.ForbiddenAsync(ct);
            return;
        }

        var response = NodePositions.From<BoardPositions>(read.Positions.Nodes);
        response.Sequence = read.Positions.Sequence;
        response.CanWrite = read.CanWrite;
        await Send.OkAsync(response, ct);
    }
}
