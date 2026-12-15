// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Graph.Contracts;
using Gaeco.Instance.Api.Messaging;
using Gaeco.Instance.Api.Services;
using Gaeco.Instance.Domain.Models.Messaging;
using Gaeco.Instance.Domain.Repositories;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace Gaeco.Instance.Api.Tests.TestData;

/// <summary>An <see cref="IGraphOutboxStore"/> that records what is saved, for the writer and the services.</summary>
internal sealed class RecordingOutbox : IGraphOutboxStore
{
    private readonly List<OutboxMessage> _added = [];

    /// <summary>The messages saved, in order: one per request.</summary>
    public List<OutboxMessage> Messages { get; } = [];

    /// <summary>The events of the messages saved, in order.</summary>
    public List<OutboxEvent> Saved => [.. Messages.SelectMany(message => message.Events)];

    /// <summary>How many times the outbox was saved, i.e. how many transactions.</summary>
    public int Saves { get; private set; }

    /// <inheritdoc />
    public void Add(OutboxMessage message) => _added.Add(message);

    /// <summary>Forgets what was saved.</summary>
    public void Reset()
    {
        _added.Clear();
        Messages.Clear();
        Saves = 0;
    }

    /// <inheritdoc />
    public Task<long> CountPending(CancellationToken cancellationToken = default) => Task.FromResult(0L);

    /// <inheritdoc />
    public Task SaveAsync(CancellationToken cancellationToken = default)
    {
        Saves++;
        Messages.AddRange(_added);
        _added.Clear();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<OutboxPublishResult> PublishNext(Func<OutboxMessage, CancellationToken, Task> publish, CancellationToken cancellationToken = default) =>
        Task.FromResult(OutboxPublishResult.Empty);

    /// <summary>The event type of a saved event.</summary>
    public static string EventType(OutboxEvent saved) => saved.Type;

    /// <summary>The body of a saved event, read by its event type.</summary>
    public static InboxEvent Body(OutboxEvent saved) => GraphJson.DeserializeInbox(saved.Type, saved.Body)!;

    /// <summary>The <c>BasedOn</c> of a saved event, or <c>null</c>.</summary>
    public static long? BasedOn(OutboxEvent saved) => Body(saved).BasedOn;

    /// <summary>The body of a saved event.</summary>
    public static T Body<T>(OutboxEvent saved) => GraphJson.Deserialize<T>(saved.Body)!;

    /// <summary>A writer over a new outbox.</summary>
    public static (GraphChangeWriter Writer, RecordingOutbox Outbox) Writer()
    {
        var outbox = new RecordingOutbox();
        return (new GraphChangeWriter(outbox, new GraphOutboxSignal()), outbox);
    }

    /// <summary>An unsigned token of user <c>user-1</c> in the groups <c>/Planners</c> and <c>/Facility</c>.</summary>
    public static string Token() =>
        new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(claims:
        [
            new Claim("sub", "user-1"),
            new Claim("groups", "/Planners"),
            new Claim("groups", "/Facility"),
        ]));
}
