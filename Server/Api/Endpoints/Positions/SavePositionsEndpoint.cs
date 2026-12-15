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
using Gaeco.Instance.Domain.Repositories;
using System.Security.Claims;

namespace Gaeco.Instance.Api.Endpoints.Positions;

/// <summary>Body of <see cref="SavePositionsEndpoint"/>.</summary>
public class SavePositionsRequest : BoardRequest
{
    /// <summary>The places to save.</summary>
    [FromBody]
    public Dto.Request.SavePositions Body { get; set; } = null!;
}

/// <summary>Rejects a save that is missing, too large, or whose columns do not line up, with 400.</summary>
public class SavePositionsRequestValidator : Validator<SavePositionsRequest>
{
    /// <summary>Checks the board and the body.</summary>
    public SavePositionsRequestValidator()
    {
        RuleFor(r => r.Board).Matches(PositionLimits.BoardPattern);
        RuleFor(r => r.Body).NotNull().WithMessage(BodyRequired.Message);
        When(r => r.Body is not null, () =>
        {
            RuleFor(r => r.Body.Placement).IsInEnum();
            RuleFor(r => r.Body.Ids)
                .NotEmpty()
                .Must(ids => ids.Count <= PositionLimits.MaxNodes)
                .WithMessage($"At most {PositionLimits.MaxNodes} places are saved at once.")
                .Must(ids => ids.All(id => !string.IsNullOrEmpty(id) && id.Length <= PositionLimits.MaxIdLength))
                .WithMessage($"Every node ID has 1 to {PositionLimits.MaxIdLength} characters.");
            RuleFor(r => r.Body)
                .Must(b => b.X.Count == b.Ids.Count && b.Y.Count == b.Ids.Count)
                .WithMessage("Ids, x and y have one entry per node.")
                .Must(b => b.X.All(float.IsFinite) && b.Y.All(float.IsFinite))
                .WithMessage("Every coordinate is a finite number.");
            RuleFor(r => r.Body.Sender).MaximumLength(PositionLimits.MaxSenderLength);
        });
    }
}

/// <summary>
/// Saves where nodes of a use case lie on one of its boards, as one write: one move, or everything
/// laid out anew. Announced on the graph hub.
/// </summary>
public class SavePositionsEndpoint(INodePositionService positions) : Endpoint<SavePositionsRequest, SavedPositions>
{
    /// <inheritdoc/>
    public override void Configure()
    {
        Put("/{useCaseId}/Instances/graph/positions/{board}");
        Description(b => b
            .WithName("SavePositions")
            .WithTags("Instances")
            .Produces(StatusCodes.Status403Forbidden));
        Summary(s =>
        {
            s.Summary = "Saves where nodes lie on a board of the use case, the last save of a node winning. Move and Arrange replace places, Place sets only those of nodes without one.";
            s.Responses[StatusCodes.Status200OK] = "The sequence the save was given, none when nothing changed, and how many places were set.";
            s.Responses[StatusCodes.Status403Forbidden] = "The caller may write nothing in the use case.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(SavePositionsRequest req, CancellationToken ct)
    {
        var body = req.Body;
        var nodes = new PlacedNode[body.Ids.Count];
        for (var at = 0; at < nodes.Length; at++)
            nodes[at] = new PlacedNode(body.Ids[at], body.X[at], body.Y[at]);
        var userId = User.FindFirstValue("sub") ?? User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

        WrittenPlaces? written;
        try
        {
            written = await positions.SaveAsync(
                RouteUseCase.Parse(req.UseCaseId), req.Board, nodes, body.Placement, body.Sender, HttpContext.BearerToken(), userId, ct);
        }
        catch (UnauthorizedAccessException)
        {
            await Send.ForbiddenAsync(ct);
            return;
        }

        await Send.OkAsync(new SavedPositions { Sequence = written?.Sequence, Written = written?.Nodes.Count ?? 0 }, ct);
    }
}
