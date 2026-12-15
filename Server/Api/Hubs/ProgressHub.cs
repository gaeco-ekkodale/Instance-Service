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
using Microsoft.AspNetCore.SignalR;

namespace Gaeco.Instance.Api.Hubs;

/// <summary>
/// Tells the clients how far the service is behind the events it consumes, so that they can show
/// that guidelines, ontologies, access rights, use cases or instances are still arriving.
/// </summary>
/// <remarks>
/// Unauthenticated for the same reasons as <see cref="GraphHub"/>: the messages carry nothing but
/// counts and the IDs of guidelines, ontologies and use cases. Names and content come from the
/// authenticated API. Every client gets every stream, so there is nothing to subscribe to.
/// </remarks>
public class ProgressHub(ConsumptionProgress progress) : Hub
{
    /// <summary>Client method invoked with the <see cref="Dto.ConsumptionProgressDTO"/> of every stream.</summary>
    public const string ProgressChangedEvent = "ProgressChanged";

    /// <summary>Sends the current state to a new client, which otherwise waits for the next change.</summary>
    public override async Task OnConnectedAsync()
    {
        await Clients.Caller.SendAsync(ProgressChangedEvent, progress.Snapshot());
        await base.OnConnectedAsync();
    }
}
