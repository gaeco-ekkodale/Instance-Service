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
using Gaeco.Instance.Api.Utilities.Interfaces;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Graph;
using Gaeco.Instance.Domain.Repositories;
using System.Diagnostics;

namespace Gaeco.Instance.Api.Services;

/// <summary>
/// Applies the messages of the state topics to the graph.
/// </summary>
public interface IGraphEventApplier
{
    /// <summary>
    /// Applies one message.
    /// </summary>
    /// <param name="message">The message, with its key already parsed.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<GraphEventOutcome> Apply(GraphStateMessage message, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads up front what applying these messages will look up: the metadata of every node they
    /// name, the use cases holding those nodes and relations, the relations parked at them, and the
    /// other ends of the relations a new node draws. Optional; without it every message looks up its own.
    /// </summary>
    /// <param name="messages">The messages about to be applied.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task Prepare(IReadOnlyCollection<GraphStateMessage> messages, CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes what the messages applied since the last flush staged, then tells the clients. Until
    /// then none of it is durable.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task Flush(CancellationToken cancellationToken = default);

    /// <summary>
    /// Drops what was staged and everything read about the nodes, e.g. after a failed flush, whose
    /// writes may have happened in part. <see cref="Prepare"/> reads the state again.
    /// </summary>
    void Discard();

    /// <summary>Where the writes of the batch spent their time, for the timing log.</summary>
    FlushTimings FlushTimings { get; }

    /// <summary>Where the last <see cref="Prepare"/> spent its time, for the timing log.</summary>
    PrepareTimings PrepareTimings { get; }
}

/// <summary>
/// The rules of a reader of the state topics, applied to this service's graph.
/// </summary>
/// <remarks>
/// The event router is the only writer of the state: it has already validated, versioned and merged
/// everything. It keeps one graph and publishes each node to the topic of every use case that may
/// read it, with the values that use case may read, and each relation where both ends are readable.
/// The graph here is shared the same way: a node and an edge exist once, and a use case holds what
/// its topic delivered (<see cref="InstanceMembership"/>, <see cref="RelationMembership"/>). A reader
/// stores what it gets:
/// <list type="bullet">
///   <item><see cref="NodeState"/> lets the use case hold the node and replaces the node:
///   classification, values, version, status and archive. A state in an older version than the
///   stored one is not written again; one in the same version, from the topic of another use case,
///   adds the values the stored state lacks. Its cause is announced either way. A state written
///   is announced to every use case holding the node, not only to the one of its topic.</item>
///   <item><see cref="RelationState"/> lets the use case hold the relation, and draws the edge once
///   both ends exist, parking it until then: after compaction a relation may come before its ends,
///   or in another transaction.</item>
///   <item>An archived node keeps its vertex, marked archived, and its edges. The reads leave out
///   the node and every edge at it, so archiving and restoring only change its status.</item>
///   <item>A tombstone lets the use case go of its key only: of the node, or of the relation. The
///   router sends a tombstone for every relation a use case may no longer read, so a node tombstone
///   leaves the relations at the node to theirs. The node is deleted with its edges, and with what
///   any use case holds of them, or the edge, once no use case holds it. One whose node, or an end
///   of whose relation, is not stored here has nothing to delete in the graph, e.g. of a use case
///   this service has deleted already; only what is parked is released.</item>
///   <item><see cref="BatchApplied"/> names its batch as a cause, and tells the clients of the use case
///   that another module's batch, e.g. an import, was applied.</item>
/// </list>
/// What a use case holds is marked with the generation of its read (<see cref="GraphStateMessage.Generation"/>),
/// so that a rebuild can let go of what its topic no longer delivers. A state the use case already
/// holds unchanged only gets the generation: nothing else is written, and only its cause is announced,
/// not even that while the topic is rebuilt.
/// The values are stored once, for all use cases: what one use case shows of them is reduced by its
/// access rights when it is read. A value no use case may read any more stays until the next version
/// of the node.
/// The clients are told which nodes changed and which changes caused it (<c>CausedBy</c>), so a
/// browser sees when its own change has arrived: once per flush and use case, after the writes. While
/// the topic of a use case is rebuilt, a change is only recorded (<see cref="RebuildChanges"/>): the
/// end of the rebuild tells the clients once.
/// <para/>
/// Scoped to one batch: the metadata it has read or written is kept for the following messages of
/// the batch (<see cref="Prepare"/>), and so are the use cases holding the nodes and relations and
/// the relations parked at them, kept up to date as the batch writes, parks and releases. The writes, deletions, parks and releases are staged and written
/// together (<see cref="Flush"/>). A message that would reverse something staged flushes first, so
/// the result is the same as applying the messages one by one.
/// </remarks>
public class GraphEventApplier(
    ILogger<GraphEventApplier> logger,
    IInstanceRepository instances,
    IGraphEventStore store,
    IGraphChangeNotifier notifier,
    IBatchAppliedNotifier batches,
    RebuildChanges? rebuildChanges = null) : IGraphEventApplier
{
    // The metadata of the nodes this batch has looked at, null for a node that does not exist; the
    // nodes read without their values, which are read again with them before they are staged.
    private readonly Dictionary<string, InstanceMetaData?> _known = new(StringComparer.Ordinal);
    private readonly HashSet<string> _withoutValues = new(StringComparer.Ordinal);

    // The use cases holding the nodes and the relations this batch has looked at, each with the
    // generation it holds them in, as the batch left them.
    private readonly Dictionary<string, Dictionary<Guid, long>> _members = new(StringComparer.Ordinal);
    private readonly Dictionary<Triple, Dictionary<Guid, long>> _relationMembers = [];

    // Whether the store may hold parked relations: unknown until Prepare asks, true once this batch parks.
    private bool _storeMayHaveParks = true;

    // The parked relations at each node whose parks are loaded, as this batch has left them.
    private readonly Dictionary<string, Dictionary<Triple, PendingRelation>> _waiting = new(StringComparer.Ordinal);
    private readonly HashSet<string> _loaded = new(StringComparer.Ordinal);

    // What is staged since the last flush: the nodes written, with both ends of each drawn edge; the
    // edges drawn; the nodes deleted; the relations deleted for good; the parks to write and those
    // to release.
    private readonly HashSet<string> _written = new(StringComparer.Ordinal);
    private readonly HashSet<Triple> _drawn = [];
    private readonly HashSet<string> _deleted = new(StringComparer.Ordinal);
    private readonly HashSet<Triple> _withdrawn = [];
    private readonly Dictionary<Triple, PendingRelation> _parks = [];
    private readonly HashSet<Triple> _releases = [];

    // What the clients are told after the next flush, per use case; the use cases whose topic is rebuilt.
    private readonly Dictionary<Guid, Announcement> _announcements = [];
    private readonly HashSet<Guid> _rebuilding = [];

    /// <inheritdoc />
    public FlushTimings FlushTimings => instances.FlushTimings;

    /// <inheritdoc />
    public PrepareTimings PrepareTimings { get; } = new();

    /// <inheritdoc />
    public async Task Prepare(IReadOnlyCollection<GraphStateMessage> messages, CancellationToken cancellationToken = default)
    {
        var timer = Stopwatch.StartNew();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var nodes = new HashSet<string>(StringComparer.Ordinal);
        var states = new HashSet<string>(StringComparer.Ordinal);
        var triples = new HashSet<Triple>();
        foreach (var message in messages)
        {
            switch (message.Key.Kind)
            {
                case GraphKeys.NodeKind:
                    ids.Add(message.Key.Parts[0]);
                    nodes.Add(message.Key.Parts[0]);
                    if (message.State is not null)
                        states.Add(message.Key.Parts[0]);
                    break;
                case GraphKeys.RelationKind:
                    ids.Add(message.Key.Parts[0]);
                    ids.Add(message.Key.Parts[2]);
                    triples.Add(new Triple(message.Key.Parts[0], message.Key.Parts[1], message.Key.Parts[2]));
                    break;
            }
        }

        ids.RemoveWhere(string.IsNullOrWhiteSpace);

        // A node state is compared with the stored values; the other nodes are only checked for
        // whether they are stored and active.
        states.IntersectWith(ids);
        var found = await instances.GetMetadata(states, cancellationToken);
        var heads = await instances.GetMetadataWithoutValues(ids.Except(states).ToList(), cancellationToken);
        foreach (var id in ids)
        {
            if (states.Contains(id))
                Remember(id, found.GetValueOrDefault(id));
            else
                Remember(id, heads.GetValueOrDefault(id), withValues: false);
        }

        // An unnamed end of a relation borrows the name of the other (Draw) and is staged with its
        // values, which are read here for the stored ends read without them.
        var borrowers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var triple in triples)
        {
            if (_known.GetValueOrDefault(triple.SubjectId) is not { } subject || _known.GetValueOrDefault(triple.ObjectId) is not { } target)
                continue;
            if (InstanceNaming.IsPlaceholder(target.Name) && !InstanceNaming.IsPlaceholder(subject.Name))
                borrowers.Add(target.Id);
            else if (InstanceNaming.IsPlaceholder(subject.Name) && !InstanceNaming.IsPlaceholder(target.Name))
                borrowers.Add(subject.Id);
        }

        borrowers.IntersectWith(_withoutValues);
        if (borrowers.Count > 0)
        {
            var withValues = await instances.GetMetadata(borrowers, cancellationToken);
            foreach (var id in borrowers)
                Remember(id, withValues.GetValueOrDefault(id));
        }

        PrepareTimings.Metadata = timer.Elapsed;
        timer.Restart();

        // Which use cases hold a node matters to its own messages only.
        nodes.RemoveWhere(string.IsNullOrWhiteSpace);
        await LoadMembers(nodes, cancellationToken);
        PrepareTimings.Memberships = timer.Elapsed;
        timer.Restart();

        await LoadRelationMembers(triples, cancellationToken);
        PrepareTimings.RelationMemberships = timer.Elapsed;
        timer.Restart();

        _storeMayHaveParks = await store.AnyParked(cancellationToken);
        await LoadWaiting(ids, cancellationToken);

        // A node that is not stored yet draws the relations parked at it once it arrives; their
        // other ends are read here, all at once.
        var ends = states
            .Where(id => _known.GetValueOrDefault(id) is null && _waiting.ContainsKey(id))
            .SelectMany(id => _waiting[id].Keys)
            .SelectMany(triple => new[] { triple.SubjectId, triple.ObjectId })
            .Where(end => !_known.ContainsKey(end))
            .ToHashSet(StringComparer.Ordinal);
        if (ends.Count > 0)
        {
            var stored = await instances.GetMetadataWithoutValues(ends, cancellationToken);
            foreach (var end in ends)
                Remember(end, stored.GetValueOrDefault(end), withValues: false);
        }

        PrepareTimings.Parks = timer.Elapsed;
    }

    /// <inheritdoc />
    public async Task Flush(CancellationToken cancellationToken = default)
    {
        await instances.FlushStaged(cancellationToken);

        // A deleted node took with it what any use case held of the relations at it.
        if (_deleted.Count > 0)
        {
            foreach (var triple in _relationMembers.Keys.Where(t => _deleted.Contains(t.SubjectId) || _deleted.Contains(t.ObjectId)).ToList())
                _relationMembers.Remove(triple);
        }

        // Parked before releasing: a relation parked and then deleted in this flush is gone after it.
        if (_parks.Count > 0)
        {
            await store.Park(_parks.Values.ToList(), cancellationToken);
            _storeMayHaveParks = true;
        }

        // After the edges are written: a park released for an edge that was never written would be
        // lost. A relation waiting for a deleted node will never be drawn, and a deleted relation
        // must not be drawn later from its park.
        if (_storeMayHaveParks)
        {
            if (_releases.Count > 0)
                await store.Release(_releases.Select(triple => (triple.SubjectId, triple.PropertyUri, triple.ObjectId)).ToList(), cancellationToken);
            if (_deleted.Count > 0)
                await store.ReleaseTouching(_deleted.ToList(), cancellationToken);
        }

        foreach (var (useCase, announcement) in _announcements)
        {
            if (!_rebuilding.Contains(useCase))
                notifier.NotifyChanged(useCase, announcement.Upserted, announcement.Deleted, announcement.CausedBy);
            else if (announcement.ChangesNodes)
                rebuildChanges?.Changed(useCase);
        }

        ForgetStaged();
    }

    /// <inheritdoc />
    public void Discard()
    {
        instances.DiscardStaged();
        ForgetStaged();
        _known.Clear();
        _withoutValues.Clear();
        _members.Clear();
        _relationMembers.Clear();
        _waiting.Clear();
        _loaded.Clear();
        _storeMayHaveParks = true;
    }

    private void ForgetStaged()
    {
        _written.Clear();
        _drawn.Clear();
        _deleted.Clear();
        _withdrawn.Clear();
        _parks.Clear();
        _releases.Clear();
        _announcements.Clear();
    }

    /// <inheritdoc />
    public async Task<GraphEventOutcome> Apply(GraphStateMessage message, CancellationToken cancellationToken = default)
    {
        if (message.Rebuilding && message.UseCase != Guid.Empty)
            _rebuilding.Add(message.UseCase);

        return (message.Key.Kind, message.State) switch
        {
            (GraphKeys.NodeKind, null) => await ApplyNodeTombstone(message, cancellationToken),
            (GraphKeys.NodeKind, NodeState node) => await ApplyNodeState(message, node, cancellationToken),
            (GraphKeys.RelationKind, null) => await ApplyRelationTombstone(message, cancellationToken),
            (GraphKeys.RelationKind, RelationState relation) => await ApplyRelationState(message, relation, cancellationToken),
            (GraphKeys.BatchKind, null) => GraphEventOutcome.Skipped("Batch tombstone."),
            (GraphKeys.BatchKind, BatchApplied batch) => ApplyBatchApplied(message, batch),
            _ => GraphEventOutcome.Rejected($"No handler for a {message.State?.GetType().Name ?? "tombstone"} under a key of kind {message.Key.Kind}."),
        };
    }

    /// <summary>The metadata of a node: from what this batch knows, else from the database.</summary>
    private async Task<InstanceMetaData?> Known(string id, CancellationToken cancellationToken)
    {
        if (_known.TryGetValue(id, out var metadata))
            return metadata;

        metadata = await instances.GetMetadata(id, cancellationToken);
        Remember(id, metadata);
        return metadata;
    }

    /// <summary>The metadata of a node with its values, as it is staged: read again if this batch read it without them.</summary>
    private async Task<InstanceMetaData?> WithValues(string id, CancellationToken cancellationToken)
    {
        if (_known.TryGetValue(id, out var metadata) && !_withoutValues.Contains(id))
            return metadata;

        metadata = await instances.GetMetadata(id, cancellationToken);
        Remember(id, metadata);
        return metadata;
    }

    /// <summary>Keeps the metadata of a node for the rest of the batch, null for one that does not exist.</summary>
    private void Remember(string id, InstanceMetaData? metadata, bool withValues = true)
    {
        _known[id] = metadata;
        if (metadata is not null && !withValues)
            _withoutValues.Add(id);
        else
            _withoutValues.Remove(id);
    }

    // ── NodeUpserted ──────────────────────────────────────────────────────────

    private async Task<GraphEventOutcome> ApplyNodeState(GraphStateMessage message, NodeState state, CancellationToken cancellationToken)
    {
        var id = message.Key.Parts[0];
        if (string.IsNullOrWhiteSpace(state.Classification))
            return GraphEventOutcome.Rejected($"Node {id} was sent without a classification.");

        // Created again after a deletion: the deletion is written first.
        if (_deleted.Contains(id))
            await Flush(cancellationToken);

        var newlyHeld = await Hold(message, id, cancellationToken);

        // A stored version is written in full, as the metadata row is written last. An older version
        // is from a topic that is behind. The same version again is a redelivery, a rebuild, the
        // router's echo of a change that changed nothing, or the state the topic of another use case
        // holds, with the values that use case may read: those the stored state lacks are added, and
        // the node is announced to be read again if that or the use case's hold changed it. Otherwise
        // only the cause is announced, so the browser that sent it stops waiting.
        var existing = await WithValues(id, cancellationToken);
        if (existing is not null && existing.Version >= state.Version)
        {
            var changed = newlyHeld;
            if (existing.Version == state.Version && ValuesLacking(existing, state) is { Count: > 0 } lacking)
            {
                var merged = new Dictionary<string, string>(existing.Properties);
                var sources = new Dictionary<string, string>(existing.Sources);
                foreach (var (key, value) in lacking)
                {
                    merged[key] = value;
                    if (state.Sources.TryGetValue(key, out var source))
                        sources[key] = source;
                }

                Remember(id, instances.StageNode(existing, ToMetadata(id, state, merged, sources)));
                _written.Add(id);
                changed = true;
            }

            if (changed)
                Announce(message.UseCase, existing.IsArchived ? [] : [id], existing.IsArchived ? [id] : [], state.CausedBy);
            else if (!message.Rebuilding)
                Announce(message.UseCase, [], [], state.CausedBy);
            return GraphEventOutcome.Skipped($"Node {id} is stored in version {existing.Version}, the message has {state.Version}.");
        }

        var isNew = existing is null;
        var isActive = state.Status != NodeStatus.Archived;
        var touched = new HashSet<string>(StringComparer.Ordinal) { id };

        Remember(id, instances.StageNode(existing, ToMetadata(id, state, ValuesOf(state), SourcesOf(state))));
        _written.Add(id);

        if (logger.IsEnabled(LogLevel.Debug))
        {
            logger.LogDebug(
                "{Action} node {NodeId} ({Classification}) in version {Version}, {Status}, for use case {UseCase}.",
                isNew ? "Created" : "Updated", id, state.Classification, state.Version, state.Status, message.UseCase);
        }

        // A new node draws the relations parked until it arrived. Archiving and restoring change the
        // status only: the edges stay, and the reads leave out those at an archived node, so the
        // clients drop or read again the node with its relations.
        if (isNew)
            touched.UnionWith(await DrawRelationsWaitingFor(id, cancellationToken));

        if (isActive)
        {
            Announce(message.UseCase, touched, [], state.CausedBy);
        }
        else
        {
            touched.Remove(id);
            Announce(message.UseCase, touched, [id], state.CausedBy);
        }

        // The node is stored once: the other use cases holding it see the change now. The same state
        // on their own topics finds this version stored and names only its cause.
        foreach (var other in (await Members(id, cancellationToken)).Keys.Where(useCase => useCase != message.UseCase))
            Announce(other, isActive ? [id] : [], isActive ? [] : [id]);

        return GraphEventOutcome.Applied();
    }

    /// <summary>The values of a node state as they are stored.</summary>
    /// <remarks>An explicitly empty value is shown as empty, the same as a value never set.</remarks>
    private static Dictionary<string, string> ValuesOf(NodeState state) =>
        state.Values
            .Where(entry => entry.Value is not null)
            .ToDictionary(entry => entry.Key, entry => entry.Value!);

    /// <summary>The effective source of each stored value of a node state.</summary>
    private static Dictionary<string, string> SourcesOf(NodeState state) =>
        state.Sources
            .Where(entry => state.Values.TryGetValue(entry.Key, out var value) && value is not null)
            .ToDictionary(entry => entry.Key, entry => entry.Value);

    /// <summary>The values of a state in the stored version that the stored state lacks.</summary>
    private static List<KeyValuePair<string, string>> ValuesLacking(InstanceMetaData existing, NodeState state) =>
        ValuesOf(state).Where(entry => !existing.Properties.ContainsKey(entry.Key)).ToList();

    /// <summary>The metadata row a node state is stored as, with the given values and their sources.</summary>
    private static InstanceMetaData ToMetadata(string id, NodeState state, Dictionary<string, string> values, Dictionary<string, string> sources) => new()
    {
        Id = id,
        Name = InstanceNaming.FromProperties(values!) ?? InstanceNaming.Fallback,
        ClassificationId = state.Classification,
        Properties = values,
        Sources = sources,
        Version = state.Version,
        Status = state.Status == NodeStatus.Archived ? InstanceStatus.Archived : InstanceStatus.Active,
        ArchivedBy = state.Archived?.By,
        ArchivedAt = state.Archived?.At,
        ArchiveCause = state.Archived?.Cause,
    };

    // ── node tombstone ────────────────────────────────────────────────────────

    private async Task<GraphEventOutcome> ApplyNodeTombstone(GraphStateMessage message, CancellationToken cancellationToken)
    {
        var id = message.Key.Parts[0];

        // Staged for writing, as a node, as a node a use case holds or as the end of a relation:
        // that is written first.
        if (_written.Contains(id))
            await Flush(cancellationToken);

        // The use case lets go of the node only: each relation it holds at it has a tombstone of its own.
        var members = await Members(id, cancellationToken);
        if (members.Remove(message.UseCase))
            instances.StageMembership(message.UseCase, id, holds: false);

        if (members.Count > 0)
        {
            logger.LogDebug("Node {NodeId} left use case {UseCase}; {Count} other use case(s) hold it.", id, message.UseCase, members.Count);
            Announce(message.UseCase, [], [id]);
            return GraphEventOutcome.Applied();
        }

        // The flush releases the relations parked at it.
        await ReleaseTouching(id, cancellationToken);

        // A node not stored here, e.g. of a use case this service has deleted already, has nothing
        // left to delete: its vertex is written before its row, and a vertex left without its row by
        // an interrupted flush gets it when the batch is read again.
        if (await Known(id, cancellationToken) is null)
            return GraphEventOutcome.Skipped($"Node {id} is not stored here.");

        // Drops the vertex with every edge on it, the metadata row, and what any use case holds of the
        // node and of the relations at it.
        instances.StageDeleteInstance(id);
        Remember(id, null);

        logger.LogDebug("Deleted node {NodeId}.", id);
        Announce(message.UseCase, [], [id]);

        return GraphEventOutcome.Applied();
    }

    // ── RelationUpserted ──────────────────────────────────────────────────────

    private async Task<GraphEventOutcome> ApplyRelationState(GraphStateMessage message, RelationState relation, CancellationToken cancellationToken)
    {
        var (subjectId, propertyUri, objectId) = (relation.Subject, relation.Predicate, relation.Object);
        if (string.IsNullOrWhiteSpace(subjectId) || string.IsNullOrWhiteSpace(propertyUri) || string.IsNullOrWhiteSpace(objectId))
            return GraphEventOutcome.Rejected($"Relation {message.Key} lacks its subject, predicate or object.");

        var triple = new Triple(subjectId, propertyUri, objectId);

        // Drawn again after it was deleted, or at a deleted node: that is written first.
        if (_withdrawn.Contains(triple) || _deleted.Contains(subjectId) || _deleted.Contains(objectId))
            await Flush(cancellationToken);

        // Held by a use case already, the edge is there once both ends exist: it is written before
        // the membership, and parked while an end is missing. Held by this use case already, nothing
        // changes but the generation.
        var members = await RelationMembers(triple, cancellationToken);
        var drawn = members.Count > 0;
        var heldHere = members.ContainsKey(message.UseCase);
        await HoldRelation(message, triple, cancellationToken);
        if (heldHere)
        {
            if (!message.Rebuilding)
                Announce(message.UseCase, [], [], relation.CausedBy);
            return GraphEventOutcome.Skipped($"Relation {message.Key} is held by use case {message.UseCase} already.");
        }

        var subject = await Known(subjectId, cancellationToken);
        var target = await Known(objectId, cancellationToken);

        // An archived end has its edges like an active one; the reads leave them out.
        if (subject is null || target is null)
        {
            await Park(triple, message.UseCase, cancellationToken);

            var waitingFor = subject is null ? subjectId : objectId;
            logger.LogDebug(
                "Relation {Subject} -{Property}-> {Object} parked: node {Missing} is missing.",
                subjectId, propertyUri, objectId, waitingFor);

            // The change has arrived, though it is not drawn yet.
            Announce(message.UseCase, [], [], relation.CausedBy);
            return GraphEventOutcome.Deferred($"Node {waitingFor} is missing.");
        }

        if (!drawn)
            await Draw(subject!, propertyUri, target!, cancellationToken);
        Announce(message.UseCase, [subjectId, objectId], [], relation.CausedBy);

        return GraphEventOutcome.Applied();
    }

    // ── relation tombstone ────────────────────────────────────────────────────

    private async Task<GraphEventOutcome> ApplyRelationTombstone(GraphStateMessage message, CancellationToken cancellationToken)
    {
        var (subjectId, propertyUri, objectId) = (message.Key.Parts[0], message.Key.Parts[1], message.Key.Parts[2]);
        var triple = new Triple(subjectId, propertyUri, objectId);

        // Drawn in this batch: that is written first.
        if (_drawn.Contains(triple))
            await Flush(cancellationToken);

        // Another use case still holds it: only this one lets go.
        var members = await RelationMembers(triple, cancellationToken);
        if (members.Remove(message.UseCase))
            instances.StageRelationMembership(message.UseCase, subjectId, propertyUri, objectId, holds: false);
        if (members.Count > 0)
        {
            Announce(message.UseCase, [subjectId, objectId], []);
            return GraphEventOutcome.Applied();
        }

        // Its park goes too, so a node that arrives later does not bring back a relation that no
        // source asserts any more.
        Release(triple);
        _withdrawn.Add(triple);

        // Without both ends stored here there is no edge: it went with its node, deleted in this
        // batch or before, e.g. with the use case.
        if (await Known(subjectId, cancellationToken) is null || await Known(objectId, cancellationToken) is null)
            return GraphEventOutcome.Skipped($"Relation {message.Key} has an end not stored here.");

        instances.StageDeleteRelation(subjectId, objectId, propertyUri);

        logger.LogDebug("Deleted relation {Subject} -{Property}-> {Object}.", subjectId, propertyUri, objectId);
        Announce(message.UseCase, [subjectId, objectId], []);

        return GraphEventOutcome.Applied();
    }

    // ── BatchApplied ────────────────────────────────────────────────────────────

    /// <summary>
    /// The batch is visible in the use case, also if none of its changes reached this topic: its id
    /// is announced as a cause, so the browser that sent it stops waiting. Not while the topic is
    /// rebuilt: those batches were announced when they were applied.
    /// </summary>
    private GraphEventOutcome ApplyBatchApplied(GraphStateMessage message, BatchApplied batch)
    {
        if (message.Rebuilding)
            return GraphEventOutcome.Skipped($"Batch {batch.BatchId} is read again in a rebuild.");

        Announce(message.UseCase, [], [], batch.BatchId);
        batches.NotifyApplied(message.UseCase, batch, message.Time);
        return GraphEventOutcome.Applied();
    }

    // ── use cases holding nodes and relations ─────────────────────────────────

    /// <summary>
    /// Lets the use case of the message hold the node in the generation of the message; written by
    /// the next flush.
    /// </summary>
    /// <returns>True if the use case did not hold it before.</returns>
    private async Task<bool> Hold(GraphStateMessage message, string id, CancellationToken cancellationToken)
    {
        if (message.UseCase == Guid.Empty)
            return false;

        var members = await Members(id, cancellationToken);
        var held = members.TryGetValue(message.UseCase, out var generation);
        if (held && generation == message.Generation)
            return false;

        members[message.UseCase] = message.Generation;
        instances.StageMembership(message.UseCase, id, holds: true, message.Generation);
        _written.Add(id);
        return !held;
    }

    /// <summary>
    /// Lets the use case of the message hold the relation in the generation of the message; written
    /// by the next flush.
    /// </summary>
    private async Task HoldRelation(GraphStateMessage message, Triple triple, CancellationToken cancellationToken)
    {
        if (message.UseCase == Guid.Empty)
            return;

        var members = await RelationMembers(triple, cancellationToken);
        if (members.TryGetValue(message.UseCase, out var generation) && generation == message.Generation)
            return;

        members[message.UseCase] = message.Generation;
        instances.StageRelationMembership(message.UseCase, triple.SubjectId, triple.PropertyUri, triple.ObjectId, holds: true, message.Generation);
    }

    /// <summary>The use cases holding a node, as this batch has left them.</summary>
    private async Task<Dictionary<Guid, long>> Members(string id, CancellationToken cancellationToken)
    {
        if (!_members.TryGetValue(id, out var members))
        {
            await LoadMembers([id], cancellationToken);
            members = _members[id];
        }

        return members;
    }

    /// <summary>The use cases holding a relation, as this batch has left them.</summary>
    private async Task<Dictionary<Guid, long>> RelationMembers(Triple triple, CancellationToken cancellationToken)
    {
        if (!_relationMembers.TryGetValue(triple, out var members))
        {
            await LoadRelationMembers([triple], cancellationToken);
            members = _relationMembers[triple];
        }

        return members;
    }

    /// <summary>Reads the use cases holding the nodes not read yet.</summary>
    private async Task LoadMembers(IReadOnlyCollection<string> ids, CancellationToken cancellationToken)
    {
        var unloaded = ids.Where(id => !_members.ContainsKey(id)).ToList();
        if (unloaded.Count == 0)
            return;

        var found = await instances.GetMemberships(unloaded, cancellationToken) ?? new Dictionary<string, IReadOnlyDictionary<Guid, long>>();
        foreach (var id in unloaded)
            _members[id] = found.TryGetValue(id, out var useCases) ? new Dictionary<Guid, long>(useCases) : [];
    }

    /// <summary>Reads the use cases holding the relations not read yet.</summary>
    private async Task LoadRelationMembers(IReadOnlyCollection<Triple> triples, CancellationToken cancellationToken)
    {
        var unloaded = triples.Where(triple => !_relationMembers.ContainsKey(triple)).ToList();
        if (unloaded.Count == 0)
            return;

        var found = await instances.GetRelationMemberships(
            unloaded.Select(triple => (triple.SubjectId, triple.PropertyUri, triple.ObjectId)).ToList(), cancellationToken) ?? [];
        foreach (var triple in unloaded)
            _relationMembers[triple] = [];
        foreach (var row in found)
            _relationMembers[new Triple(row.SubjectId, row.PredicateUri, row.ObjectId)][row.UseCaseId] = row.Generation;
    }

    // ── parked relations ──────────────────────────────────────────────────────

    /// <summary>
    /// Draws every parked relation whose ends both exist now that <paramref name="nodeId"/> does.
    /// Their parks are released by the flush that writes their edges.
    /// </summary>
    /// <returns>The other ends of the relations drawn.</returns>
    private async Task<IReadOnlyCollection<string>> DrawRelationsWaitingFor(string nodeId, CancellationToken cancellationToken)
    {
        var waiting = await WaitingAt(nodeId, cancellationToken);
        if (waiting.Count == 0)
            return [];

        var others = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pending in waiting)
        {
            var subject = await Known(pending.SubjectId, cancellationToken);
            var target = await Known(pending.ObjectId, cancellationToken);

            // The other end is still missing: leave it parked.
            if (subject is null || target is null)
                continue;

            await Draw(subject!, pending.PropertyUri, target!, cancellationToken);
            Release(Triple.Of(pending));
            others.Add(pending.SubjectId == nodeId ? pending.ObjectId : pending.SubjectId);

            logger.LogDebug(
                "Parked relation {Subject} -{Property}-> {Object} drawn now that node {NodeId} exists.",
                pending.SubjectId, pending.PropertyUri, pending.ObjectId, nodeId);
        }

        return others;
    }

    /// <summary>Parks a relation, unless it is parked already; written by the next flush.</summary>
    private async Task Park(Triple triple, Guid useCase, CancellationToken cancellationToken)
    {
        await LoadWaiting([triple.SubjectId, triple.ObjectId], cancellationToken);
        if (_waiting.TryGetValue(triple.SubjectId, out var atSubject) && atSubject.ContainsKey(triple))
            return;

        var pending = new PendingRelation
        {
            SubjectId = triple.SubjectId,
            PropertyUri = triple.PropertyUri,
            ObjectId = triple.ObjectId,
            UseCaseId = useCase,
        };

        // Parked again after it was released in this flush: the stored park, if any, stays.
        if (!_releases.Remove(triple))
            _parks[triple] = pending;

        AddWaiting(pending);
    }

    /// <summary>
    /// Releases the park of a relation, whether it exists or not; written by the next flush. The
    /// parks of its ends need not be read for it: those read later leave it out (<see cref="LoadWaiting"/>).
    /// </summary>
    private void Release(Triple triple)
    {
        RemoveWaiting(triple);
        _parks.Remove(triple);
        _releases.Add(triple);
    }

    /// <summary>Releases the parks at a node that is deleted; written by the next flush.</summary>
    private async Task ReleaseTouching(string nodeId, CancellationToken cancellationToken)
    {
        await LoadWaiting([nodeId], cancellationToken);
        if (_waiting.TryGetValue(nodeId, out var atNode))
        {
            foreach (var triple in atNode.Keys.ToList())
            {
                RemoveWaiting(triple);
                _parks.Remove(triple);
            }
        }

        _deleted.Add(nodeId);
    }

    /// <summary>The relations parked at a node, as this batch has left them.</summary>
    private async Task<IReadOnlyList<PendingRelation>> WaitingAt(string nodeId, CancellationToken cancellationToken)
    {
        await LoadWaiting([nodeId], cancellationToken);
        return _waiting.TryGetValue(nodeId, out var atNode)
            ? atNode.Values.OrderBy(pending => pending.ReceivedAt).ToList()
            : [];
    }

    /// <summary>Reads the stored parks at the nodes not read yet, leaving out those this batch has released.</summary>
    private async Task LoadWaiting(IReadOnlyCollection<string> nodeIds, CancellationToken cancellationToken)
    {
        var unloaded = nodeIds.Where(id => !_loaded.Contains(id)).ToList();
        if (unloaded.Count == 0)
            return;

        if (_storeMayHaveParks)
        {
            foreach (var pending in await store.WaitingFor(unloaded, cancellationToken) ?? [])
            {
                if (!_releases.Contains(Triple.Of(pending)) && !_deleted.Contains(pending.SubjectId) && !_deleted.Contains(pending.ObjectId))
                    AddWaiting(pending);
            }
        }

        _loaded.UnionWith(unloaded);
    }

    private void AddWaiting(PendingRelation pending)
    {
        var triple = Triple.Of(pending);
        foreach (var end in new[] { pending.SubjectId, pending.ObjectId })
        {
            if (!_waiting.TryGetValue(end, out var atEnd))
                _waiting[end] = atEnd = [];
            atEnd.TryAdd(triple, pending);
        }
    }

    private void RemoveWaiting(Triple triple)
    {
        if (_waiting.TryGetValue(triple.SubjectId, out var atSubject))
            atSubject.Remove(triple);
        if (_waiting.TryGetValue(triple.ObjectId, out var atObject))
            atObject.Remove(triple);
    }

    // ── shared ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Stages the edge and lets an unnamed end borrow the name of the named one.
    /// </summary>
    private async Task Draw(InstanceMetaData subject, string propertyUri, InstanceMetaData target, CancellationToken cancellationToken)
    {
        instances.StageRelation(subject.Id, target.Id, propertyUri);
        _drawn.Add(new Triple(subject.Id, propertyUri, target.Id));
        _written.Add(subject.Id);
        _written.Add(target.Id);

        // An address carries no name of its own; it is identified by the building it belongs to.
        // This is the first moment both ends are known, so it is where the name can be borrowed.
        if (InstanceNaming.IsPlaceholder(target.Name) && !InstanceNaming.IsPlaceholder(subject.Name))
            await StageName(target.Id, subject.Name, cancellationToken);
        else if (InstanceNaming.IsPlaceholder(subject.Name) && !InstanceNaming.IsPlaceholder(target.Name))
            await StageName(subject.Id, target.Name, cancellationToken);
    }

    /// <summary>Stages a node under another name, with the values it is stored with.</summary>
    private async Task StageName(string id, string name, CancellationToken cancellationToken)
    {
        if (await WithValues(id, cancellationToken) is { } node)
            instances.StageName(node, name);
    }

    /// <summary>Collects a change for the clients of a use case, told after the next flush.</summary>
    private void Announce(Guid useCase, IEnumerable<string> upserted, IEnumerable<string> deleted, string? causedBy = null)
    {
        if (useCase == Guid.Empty)
            return;

        if (!_announcements.TryGetValue(useCase, out var announcement))
            _announcements[useCase] = announcement = new Announcement();
        announcement.Add(upserted, deleted, causedBy);
    }

    /// <summary>A relation by subject, predicate and object.</summary>
    private readonly record struct Triple(string SubjectId, string PropertyUri, string ObjectId)
    {
        public static Triple Of(PendingRelation pending) => new(pending.SubjectId, pending.PropertyUri, pending.ObjectId);
    }

    /// <summary>The changes of one use case since the last flush, the last change of each node winning.</summary>
    private sealed class Announcement
    {
        private readonly Dictionary<string, bool> _deletedById = new(StringComparer.Ordinal);
        private readonly HashSet<string> _causedBy = new(StringComparer.Ordinal);

        public IReadOnlyCollection<string> Upserted => [.. _deletedById.Where(entry => !entry.Value).Select(entry => entry.Key)];

        public IReadOnlyCollection<string> Deleted => [.. _deletedById.Where(entry => entry.Value).Select(entry => entry.Key)];

        public IReadOnlyCollection<string> CausedBy => [.. _causedBy];

        /// <summary>Whether a node changed, not only a cause arrived.</summary>
        public bool ChangesNodes => _deletedById.Count > 0;

        public void Add(IEnumerable<string> upserted, IEnumerable<string> deleted, string? causedBy)
        {
            foreach (var id in upserted)
                _deletedById[id] = false;
            foreach (var id in deleted)
                _deletedById[id] = true;
            if (!string.IsNullOrEmpty(causedBy))
                _causedBy.Add(causedBy);
        }
    }
}
