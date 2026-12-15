// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.Instance.Api.Messaging;

/// <summary>
/// The use cases the use case projection reported upserted or deleted since the service started, for
/// <see cref="Consumers.GraphChangesConsumer"/>: it reads the state topic of every use case it knows.
/// </summary>
/// <remarks>
/// The projection's hook reports inside the transaction of its batch, before it commits, so the
/// reader takes the reports from here rather than from the database. A report of a batch that rolls
/// back comes again when the batch is read again; the reader handles each report as often as it comes.
/// The last report of a use case wins. Kept for the life of the service: a reader that restarts
/// takes every report again on top of what the database holds.
/// </remarks>
public sealed class StateTopicUseCases
{
    private readonly Lock _lock = new();

    /// <summary>Every reported use case, true if its last report is a deletion.</summary>
    private readonly Dictionary<Guid, bool> _deleted = [];

    /// <summary>The use cases reported since the reader last took the changes.</summary>
    private readonly HashSet<Guid> _changed = [];

    /// <summary>The use case exists: the reader reads its state topic.</summary>
    public void Upserted(Guid useCaseId) => Report(useCaseId, deleted: false);

    /// <summary>The use case is deleted: the reader stops reading its state topic and takes it out of the graph.</summary>
    public void Deleted(Guid useCaseId) => Report(useCaseId, deleted: true);

    /// <summary>Every use case reported since the service started, true if deleted; also takes the changes.</summary>
    public IReadOnlyDictionary<Guid, bool> TakeAll()
    {
        lock (_lock)
        {
            _changed.Clear();
            return new Dictionary<Guid, bool>(_deleted);
        }
    }

    /// <summary>The use cases reported since the last take, each with its last report (true if deleted).</summary>
    public IReadOnlyList<(Guid UseCaseId, bool Deleted)> TakeChanged()
    {
        lock (_lock)
        {
            if (_changed.Count == 0)
                return [];
            var changed = _changed.Select(id => (id, _deleted[id])).ToList();
            _changed.Clear();
            return changed;
        }
    }

    private void Report(Guid useCaseId, bool deleted)
    {
        lock (_lock)
        {
            _deleted[useCaseId] = deleted;
            _changed.Add(useCaseId);
        }
    }
}
