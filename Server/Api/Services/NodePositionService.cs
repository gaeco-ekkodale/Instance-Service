// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Api.Hubs;
using Gaeco.Instance.Api.Utilities;
using Gaeco.Instance.Api.Utilities.Provider;
using Gaeco.Instance.Domain.Models.Enums;
using Gaeco.Instance.Domain.Repositories;

namespace Gaeco.Instance.Api.Services;

/// <summary>The places of a board as read, and whether the caller may change them.</summary>
/// <param name="Positions">The places.</param>
/// <param name="CanWrite">Whether the caller may place nodes on the board.</param>
public sealed record BoardRead(BoardPlaces Positions, bool CanWrite);

/// <summary>
/// Reads and saves where the nodes of a use case lie on its boards. Whoever has a right in the use
/// case reads them; whoever may write in it, on any classification, places them. Saved places are
/// announced on the graph hub.
/// </summary>
public interface INodePositionService
{
    /// <summary>The places of a board set after <paramref name="since"/>, all for 0.</summary>
    /// <exception cref="UnauthorizedAccessException">The caller has no right in the use case.</exception>
    Task<BoardRead> ReadAsync(Guid useCaseId, string board, long since, string token, CancellationToken ct = default);

    /// <summary>Saves places as one write and announces it.</summary>
    /// <returns>What was written, or <c>null</c> when nothing was.</returns>
    /// <exception cref="UnauthorizedAccessException">The caller may write nothing in the use case.</exception>
    Task<WrittenPlaces?> SaveAsync(
        Guid useCaseId, string board, IReadOnlyCollection<PlacedNode> nodes, Placement placement, string? sender, string token, string userId, CancellationToken ct = default);
}

/// <inheritdoc />
public class NodePositionService(
    INodePositionStore store,
    IUserGroupProvider userGroups,
    IAccessRightsProvider accessRights,
    IPositionChangeNotifier notifier) : INodePositionService
{
    /// <inheritdoc />
    public async Task<BoardRead> ReadAsync(Guid useCaseId, string board, long since, string token, CancellationToken ct = default)
    {
        var rights = await RightsAsync(useCaseId, token, ct);
        if (rights.Count == 0)
            throw new UnauthorizedAccessException("You have no right in this use case.");

        var positions = await store.Read(useCaseId, board, since, ct);
        return new BoardRead(positions, rights.Values.Any(CanWrite));
    }

    /// <inheritdoc />
    public async Task<WrittenPlaces?> SaveAsync(
        Guid useCaseId, string board, IReadOnlyCollection<PlacedNode> nodes, Placement placement, string? sender, string token, string userId, CancellationToken ct = default)
    {
        var rights = await RightsAsync(useCaseId, token, ct);
        if (!rights.Values.Any(CanWrite))
            throw new UnauthorizedAccessException("You may not place instances in this use case.");

        var written = await store.Write(useCaseId, board, nodes, placement, userId, ct);
        if (written is null)
            return null;

        notifier.Notify(useCaseId, new PositionsChanged(
            board,
            written.Sequence,
            placement.ToString(),
            sender,
            written.Nodes.Count > GraphHub.MaxAnnouncedIds ? null : Dto.NodePositions.From<Dto.NodePositions>(written.Nodes)));
        return written;
    }

    /// <summary>The accessibility of the caller per classification of the use case.</summary>
    private async Task<IReadOnlyDictionary<string, Accessibility>> RightsAsync(Guid useCaseId, string token, CancellationToken ct)
    {
        var groups = await userGroups.GetUserGroupIdsAsync(token, ct);
        return await accessRights.GetAccessibilitiesAsync(useCaseId, groups, ct);
    }

    /// <summary>A Write right on any property of a classification.</summary>
    private static bool CanWrite(Accessibility accessibility) =>
        accessibility is Accessibility.FullControl or Accessibility.ReadWrite;
}
