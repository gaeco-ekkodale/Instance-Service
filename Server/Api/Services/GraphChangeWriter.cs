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
using Gaeco.Instance.Domain.Models.Messaging;
using Gaeco.Instance.Domain.Repositories;
using System.IdentityModel.Tokens.Jwt;

namespace Gaeco.Instance.Api.Services;

/// <summary>Who makes a change: the <c>sub</c> of the caller, sent as <see cref="InboxEvent.Actor"/>.</summary>
/// <param name="Sub">The user, or <c>null</c> when the token carries none.</param>
public sealed record GraphActor(string? Sub)
{
    /// <summary>Nobody in particular, e.g. in tests.</summary>
    public static readonly GraphActor None = new((string?)null);

    /// <summary>
    /// The caller a bearer token was issued to. Read without validating: the request has already
    /// been authenticated, and the router records the actor without checking it.
    /// </summary>
    /// <param name="token">The raw bearer token, without the scheme.</param>
    public static GraphActor FromToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
            return None;

        try
        {
            return new GraphActor(new JwtSecurityTokenHandler().ReadJwtToken(token).Subject);
        }
        catch (ArgumentException)
        {
            return None;
        }
    }
}

/// <summary>
/// Records the graph changes of one request in the outbox. Nothing waits for the event router, and it
/// sends nothing back: it echoes a single change on the state topic with its event id as
/// <c>CausedBy</c>, however it ended, names the batch id as the cause of a change batch's states, and
/// keeps conflicts for its UI.
/// </summary>
/// <remarks>
/// Nothing is written to the graph here: the changes go to the service's inbox, the event router
/// applies or refuses them, and the graph follows its state topic like every other reader.
/// <para/>
/// The changes carry no <c>Source</c>: the router takes the module from the inbox, so their effective
/// source is the module. A change with <c>basedOn</c> is merged against that node version; a node
/// upsert without it says the node exists, which is how a new node is created.
/// <para/>
/// One change is sent as a single change; several are one change batch (<see cref="BatchMode.Changes"/>),
/// which the router applies as a whole or not at all.
/// </remarks>
public interface IGraphChangeWriter
{
    /// <summary>
    /// Adds a <see cref="NodeUpserted"/>: creates the node, sets values, or restores it.
    /// Nothing is saved until <see cref="SaveAsync"/>.
    /// </summary>
    /// <param name="useCaseId">The use case of the change.</param>
    /// <param name="actor">Who makes it.</param>
    /// <param name="nodeId">The node.</param>
    /// <param name="classification">The classification of the node.</param>
    /// <param name="values">The values to set by property identifier; null is explicitly empty. Values not listed stay.</param>
    /// <param name="basedOn">The node version the change is based on; null for a new node.</param>
    /// <param name="status">
    /// <see cref="NodeStatus.Archived"/> archives the node for everyone; <see cref="NodeStatus.Active"/>
    /// restores a node this service archived. Null leaves the status.
    /// </param>
    /// <returns>The event id of the change.</returns>
    string UpsertNode(
        Guid useCaseId, GraphActor actor, string nodeId, string classification,
        IReadOnlyDictionary<string, string?>? values, long? basedOn, string? status = null);

    /// <summary>
    /// Adds a <see cref="NodeDeleted"/>: withdraws that this service knows the node, and its values of
    /// it. The router deletes the node for good once no source knows it any more; while another source
    /// does, e.g. an import, the node stays.
    /// </summary>
    /// <param name="useCaseId">The use case of the change.</param>
    /// <param name="actor">Who makes it.</param>
    /// <param name="nodeId">The node.</param>
    /// <returns>The event id of the change.</returns>
    string DeleteNode(Guid useCaseId, GraphActor actor, string nodeId);

    /// <summary>
    /// Adds a <see cref="RelationUpserted"/> with <see cref="NodeStatus.Active"/>: asserts the relation,
    /// and brings it back if this service removed it.
    /// </summary>
    /// <param name="useCaseId">The use case of the change.</param>
    /// <param name="actor">Who makes it.</param>
    /// <param name="relation">The relation.</param>
    /// <param name="basedOn">The version of the subject the change is based on; null for a new subject.</param>
    /// <returns>The event id of the change.</returns>
    string UpsertRelation(Guid useCaseId, GraphActor actor, IRelation relation, long? basedOn);

    /// <summary>
    /// Adds a <see cref="RelationUpserted"/> with <see cref="NodeStatus.Archived"/>: removes the relation
    /// for everyone, also while other sources assert it.
    /// </summary>
    /// <param name="useCaseId">The use case of the change.</param>
    /// <param name="actor">Who makes it.</param>
    /// <param name="relation">The relation.</param>
    /// <param name="basedOn">The version of the subject the change is based on.</param>
    /// <returns>The event id of the change.</returns>
    string DeleteRelation(Guid useCaseId, GraphActor actor, IRelation relation, long basedOn);

    /// <summary>
    /// Saves the changes added so far as one outbox message and wakes the worker that publishes it.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// What the client waits for as <c>CausedBy</c> on the graph hub: the event id of a single change,
    /// the batch id of several.
    /// </returns>
    Task<GraphWriteResult> SaveAsync(CancellationToken cancellationToken = default);
}

/// <summary>The triple of a relation, to hand to <see cref="IGraphChangeWriter"/>.</summary>
/// <param name="Subject">The id of the node the relation starts at.</param>
/// <param name="Predicate">The ontology object property, as its full URI.</param>
/// <param name="Object">The id of the node the relation points at.</param>
public sealed record GraphRelation(string Subject, string Predicate, string Object) : IRelation;

/// <inheritdoc />
public class GraphChangeWriter(IGraphOutboxStore outbox, GraphOutboxSignal signal) : IGraphChangeWriter
{
    private readonly List<OutboxEvent> _pending = [];

    /// <inheritdoc />
    public string UpsertNode(
        Guid useCaseId, GraphActor actor, string nodeId, string classification,
        IReadOnlyDictionary<string, string?>? values, long? basedOn, string? status = null) =>
        Add(new NodeUpserted
        {
            UseCaseId = useCaseId,
            Actor = actor.Sub,
            BasedOn = basedOn,
            NodeId = nodeId,
            Classification = classification,
            Values = values is { Count: > 0 } ? values : null,
            Status = status,
        });

    /// <inheritdoc />
    public string DeleteNode(Guid useCaseId, GraphActor actor, string nodeId) =>
        Add(new NodeDeleted
        {
            UseCaseId = useCaseId,
            Actor = actor.Sub,
            NodeId = nodeId,
        });

    /// <inheritdoc />
    public string UpsertRelation(Guid useCaseId, GraphActor actor, IRelation relation, long? basedOn) =>
        Add(new RelationUpserted
        {
            UseCaseId = useCaseId,
            Actor = actor.Sub,
            BasedOn = basedOn,
            Subject = relation.Subject,
            Predicate = relation.Predicate,
            Object = relation.Object,
            Status = NodeStatus.Active,
        });

    /// <inheritdoc />
    public string DeleteRelation(Guid useCaseId, GraphActor actor, IRelation relation, long basedOn) =>
        Add(new RelationUpserted
        {
            UseCaseId = useCaseId,
            Actor = actor.Sub,
            BasedOn = basedOn,
            Subject = relation.Subject,
            Predicate = relation.Predicate,
            Object = relation.Object,
            Status = NodeStatus.Archived,
        });

    /// <inheritdoc />
    public async Task<GraphWriteResult> SaveAsync(CancellationToken cancellationToken = default)
    {
        if (_pending.Count == 0)
            return GraphWriteResult.Unchanged;

        var message = new OutboxMessage
        {
            BatchId = _pending.Count > 1 ? Guid.NewGuid() : null,
            Events = [.. _pending],
        };
        outbox.Add(message);
        await outbox.SaveAsync(cancellationToken);
        _pending.Clear();
        signal.Wake();

        return new GraphWriteResult([message.BatchId?.ToString("D") ?? message.Events[0].Id]);
    }

    private string Add(InboxEvent change)
    {
        var id = Guid.NewGuid().ToString();
        _pending.Add(new OutboxEvent { Type = GraphEventTypes.Of(change), Id = id, Body = GraphJson.Serialize(change) });
        return id;
    }
}
