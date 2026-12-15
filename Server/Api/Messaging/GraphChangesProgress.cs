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

/// <summary>How far the state topic of one use case is read.</summary>
/// <param name="Position">The read position saved with the data; 0 while nothing is saved.</param>
/// <param name="Pending">
/// The client's cached end of the partition (high watermark) minus <paramref name="Position"/>; 0 when
/// <paramref name="CaughtUp"/>. Commit markers count, so it may stay above 0 until the end is read.
/// </param>
/// <param name="Rebuilding">
/// True while the topic is read again from its start, also while an empty topic is kept from
/// replacing the use case, and while the topic is missing and the use case holds anything.
/// </param>
/// <param name="CaughtUp">
/// True only while <paramref name="Position"/> is the end of the committed data (partition EOF under
/// <c>read_committed</c>), or while the topic is missing and the use case holds nothing.
/// </param>
public sealed record UseCaseReadProgress(long Position, long Pending, bool Rebuilding, bool CaughtUp);

/// <summary>The state of the state topic reader over all use cases.</summary>
public sealed record GraphChangesState
{
    /// <summary>The state per use case whose topic the reader reads.</summary>
    public IReadOnlyDictionary<Guid, UseCaseReadProgress> UseCases { get; init; } = new Dictionary<Guid, UseCaseReadProgress>();

    /// <summary>Whether the reader has looked for the topics of the use cases it knows since it (re)started.</summary>
    public bool Listed { get; init; }

    /// <summary>True once the reader has looked for the topics and every use case is caught up.</summary>
    public bool CaughtUp => Listed && UseCases.Values.All(u => u.CaughtUp);

    /// <summary>True while any use case is rebuilt.</summary>
    public bool Rebuilding => UseCases.Values.Any(u => u.Rebuilding);

    /// <summary>The messages not applied yet, over all use cases.</summary>
    public long Pending => UseCases.Values.Sum(u => u.Pending);

    /// <summary>The error that last restarted the reader; null again once the reader saves.</summary>
    public string? LastError { get; init; }
}

/// <summary>
/// The progress of <see cref="Consumers.GraphChangesConsumer"/>; written by the reader, read from any
/// thread.
/// </summary>
public sealed class GraphChangesProgress
{
    private readonly Lock _lock = new();
    private GraphChangesState _current = new();

    /// <summary>
    /// Raised after <see cref="Current"/> changed, on the reader's thread: a handler returns at once and
    /// does not throw.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>The latest state. Replaced as a whole, never changed.</summary>
    public GraphChangesState Current => Volatile.Read(ref _current);

    /// <summary>Sets the state of one use case; a null <paramref name="pending"/> keeps the last one.</summary>
    public void Set(Guid useCaseId, long position, long? pending, bool rebuilding, bool caughtUp) => Update(state =>
    {
        var last = state.UseCases.GetValueOrDefault(useCaseId);
        var next = new UseCaseReadProgress(position, caughtUp ? 0 : Math.Max(0, pending ?? last?.Pending ?? 0), rebuilding, caughtUp);
        if (next == last)
            return state;
        var useCases = new Dictionary<Guid, UseCaseReadProgress>(state.UseCases) { [useCaseId] = next };
        return state with { UseCases = useCases };
    });

    /// <summary>Forgets a use case, e.g. one taken out of the graph.</summary>
    public void Remove(Guid useCaseId) => Update(state =>
    {
        if (!state.UseCases.ContainsKey(useCaseId))
            return state;
        var useCases = new Dictionary<Guid, UseCaseReadProgress>(state.UseCases);
        useCases.Remove(useCaseId);
        return state with { UseCases = useCases };
    });

    /// <summary>The reader has looked for the topics of the use cases it knows.</summary>
    public void SetListed() => Update(state => state.Listed ? state : state with { Listed = true });

    /// <summary>Sets the error that restarted the reader, or clears it once the reader saves.</summary>
    public void SetError(string? error) => Update(state => state.LastError == error ? state : state with { LastError = error });

    /// <summary>The reader starts over: no use case is read until it has looked for the topics again.</summary>
    public void Restart() => Update(state => state is { Listed: false, UseCases.Count: 0 } ? state : new GraphChangesState { LastError = state.LastError });

    /// <summary>Applies <paramref name="change"/>; it returns the same state when nothing changes.</summary>
    private void Update(Func<GraphChangesState, GraphChangesState> change)
    {
        lock (_lock)
        {
            var next = change(_current);
            if (ReferenceEquals(next, _current))
                return;
            Volatile.Write(ref _current, next);
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
