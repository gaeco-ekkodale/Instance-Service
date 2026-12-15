// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Globalization;
using System.Text;
using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Gaeco.Graph.Contracts;
using Gaeco.UseCase.Projection;
using Gaeco.Instance.Api.Options;
using Gaeco.Instance.Api.Services;
using Gaeco.Instance.Api.Utilities.Interfaces;
using Gaeco.Instance.Domain.Repositories;
using Microsoft.Extensions.Options;

namespace Gaeco.Instance.Api.Messaging.Consumers;

/// <summary>The topics changed under the reader; it starts over and decides from the database where to read.</summary>
internal sealed class RestartException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Reads the state topic (<see cref="GraphTopics.Current(Guid)"/>) of every use case it knows that is
/// assigned to the service (<see cref="IAssignedUseCases"/>) with <c>read_committed</c>, partition 0
/// assigned by itself, from the positions stored in the database, and applies them to the graph
/// (<see cref="GraphChangesHandler"/>).
/// </summary>
/// <remarks>
/// The reading rules of the event contract (<c>docs/developer/06-contract.md</c> §6 in the EventRouter repository),
/// as <c>Gaeco.Graph.Projection</c> follows them, with the graph in ArcadeDB instead of its tables:
/// <list type="bullet">
///   <item>The use cases come from the use case projection: those it holds and those with a stored
///   position at start, then what its hook reports (<see cref="StateTopicUseCases"/>). Of these the
///   reader reads the assigned ones, each at its checkpoint (<c>consumer_checkpoint</c>, with the topic
///   id). It asks for the assigned use cases at its start and when the projection reports a new use
///   case, and takes every later answer of the broker, which the requests of the API ask for
///   (<see cref="IAssignedUseCases.Version"/>); never on a timer. A topic the service does not see
///   (not assigned, or not created yet) is not looked for until such an answer. A use case no longer
///   assigned is no longer read; what it holds and its checkpoint stay. A deleted use case is no longer
///   read, then taken out of the graph and off its boards (<see cref="UseCaseCleanup"/>) and its
///   checkpoint deleted.</item>
///   <item>A topic without a checkpoint, with another topic id, with a position outside its
///   partition, or with unread messages older than its <c>delete.retention.ms</c> (compaction may have
///   removed tombstones among them) is rebuilt: read from its start under a new generation, higher
///   than any the use case holds, while the use case stays as it is. What the topic delivers is marked
///   with the generation (<see cref="Domain.Models.InstanceMembership.Generation"/>); at the end of the
///   committed data, what the use case still holds in a lower generation is taken out, and only then
///   the rebuild ends. An interrupted rebuild resumes at its stored position. While a topic is rebuilt
///   its clients are not told of each batch; the end tells them once, if the rebuild changed
///   anything.</item>
///   <item>A rebuild that reaches the end without having read a message keeps the use case while it
///   holds anything, and waits for messages: an empty topic never replaces data.</item>
///   <item>Every save of a position is conditional on the position, generation and rebuild mark the
///   reader last saw (<see cref="IConsumerCheckpointStore"/>): a second reader on the database fails
///   and starts over instead of moving it.</item>
///   <item>The reader asks the broker only when it starts reading a topic: at its start, after a
///   restart, and for a use case reported or assigned later. The offsets come from
///   the consumer (watermarks, <c>offsetsForTimes</c>); the topic id and <c>delete.retention.ms</c> from
///   an admin client on the consumer's connection, which may wait behind the fetch the broker holds. An
///   idle reader keeps one fetch open, which the broker answers as soon as data arrives, or empty after
///   <c>fetch.wait.max.ms</c>; a topic is at its end once the reader has consumed up to the high
///   watermark of the last fetch answer.</item>
///   <item>The topic id is compared with the checkpoint only when the reader starts reading the
///   topic; never while it reads, never on a timer. A topic recreated empty or shorter than the read
///   position fails the next fetch (offset out of range); a deleted one reaches the error handler once
///   the client stops waiting for it (<c>topic.metadata.propagation.max.ms</c>, 30 s). Both restart the
///   reader, which then compares the topic id. A topic deleted and recreated within that time and
///   filled past the read position is read on at the old offset. Any failure restarts the reader after
///   1, 2, 4 … up to 60 s; <see cref="GraphChangesState.LastError"/> shows it.</item>
/// </list>
/// The router writes each fan-out in one transaction, so once the reader has reached the end of a
/// topic every transaction it read is complete: only then, with that end saved as the position, is
/// the use case caught up (<see cref="GraphChangesProgress"/>); a batch makes it not caught up before
/// it is applied. One reader per database: there is no group rebalance.
/// </remarks>
public sealed class GraphChangesConsumer(
    IServiceScopeFactory scopes,
    IOptions<KafkaOptions> kafkaOptions,
    GraphChangesProgress progress,
    StateTopicUseCases useCases,
    IAssignedUseCases assignedUseCases,
    UseCaseCleanup cleanup,
    UseCaseGraphRemoval removal,
    RebuildChanges rebuildChanges,
    IGraphChangeNotifier notifier,
    ILogger<GraphChangesConsumer> logger) : BackgroundService
{
    /// <summary>The most messages handled together; a batch takes only what is fetched already.</summary>
    public const int BatchSize = 2000;

    /// <summary>The message bytes at which a batch ends.</summary>
    private const int MaxBatchBytes = KafkaOptions.FetchMaxBytes;

    /// <summary>The topic setting of how long compaction keeps a tombstone.</summary>
    internal const string DeleteRetention = "delete.retention.ms";

    /// <summary>How long a broker request may take, besides waiting behind a held fetch.</summary>
    private static readonly TimeSpan BrokerTimeout = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan FirstLookupDelay = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan MaxDelay = TimeSpan.FromSeconds(60);

    private readonly KafkaOptions _kafka = kafkaOptions.Value;

    /// <summary>The connection state of the reader's consumer, logged on change.</summary>
    private readonly KafkaConnectionLog _connection = new(logger, kafkaOptions.Value.ConsumerGroup("graph-current"));

    /// <summary>Failures in a row; reset once the reader saves.</summary>
    private int _failures;

    /// <summary>A topic error the client reported to its error handler, until the reader takes it.</summary>
    private Error? _topicError;

    /// <summary>The timeout of a broker request: <see cref="BrokerTimeout"/> plus the longest wait behind a held fetch.</summary>
    private TimeSpan _requestTimeout = BrokerTimeout;

    /// <summary>The reader's view of one assigned topic; consumer thread only.</summary>
    private sealed class TopicState(string name, Guid useCaseId)
    {
        public string Name { get; } = name;

        public Guid UseCaseId { get; } = useCaseId;

        /// <summary>The generation of the read; what it delivers is marked with it.</summary>
        public long Generation { get; set; }

        /// <summary>The read position saved in the database.</summary>
        public long Next { get; set; }

        public bool Rebuilding { get; set; }

        /// <summary>Whether the rebuild has read a message.</summary>
        public bool Read { get; set; }

        /// <summary>Whether the reader is at the end of the topic and has read nothing since.</summary>
        public bool AtEnd { get; set; }
    }

    /// <summary>When the reader looks for the topic of an assigned use case it does not read yet; consumer thread only.</summary>
    private sealed class Lookup
    {
        /// <summary>When the reader looks for the topic.</summary>
        public DateTime Next { get; set; }

        /// <summary>The wait after the next lookup that cannot read the offsets of the topic.</summary>
        public TimeSpan Delay { get; set; } = FirstLookupDelay;
    }

    /// <summary>
    /// Changes other client settings, e.g. smaller fetch sizes in a test. The settings the reading
    /// rules depend on are set after it.
    /// </summary>
    public Action<ConsumerConfig>? Configure { get; init; }

    /// <summary>The consumer group, also the client id; the client commits the stored positions to it for monitoring only.</summary>
    private string ConsumerGroup => _kafka.ConsumerGroup("graph-current");

    /// <summary>
    /// The client settings of the reader: the buffer limits, which <see cref="Configure"/> may change,
    /// then the login, then the settings the reading rules depend on (among them
    /// <c>fetch.wait.max.ms</c> and <c>fetch.queue.backoff.ms</c>), which it cannot change.
    /// </summary>
    internal ConsumerConfig CreateConsumerConfig()
    {
        var config = new ConsumerConfig();
        KafkaOptions.LimitBuffers(config);
        Configure?.Invoke(config);
        _kafka.ApplyLogin(config);

        config.BootstrapServers = _kafka.Address;
        // Fetch again at once when the local queue has room, not after the default 1 s.
        config.FetchQueueBackoffMs = 0;
        // The broker answers a fetch as soon as data arrives; the wait only bounds an empty answer.
        config.FetchWaitMaxMs = 5000;
        // Only for the monitoring commit; the reader assigns its topics itself.
        config.GroupId = ConsumerGroup;
        config.ClientId = ConsumerGroup;
        config.IsolationLevel = IsolationLevel.ReadCommitted;
        // The client commits what the reader stores after each save; it is never read back.
        config.EnableAutoCommit = true;
        config.EnableAutoOffsetStore = false;
        // Start positions come from the database; a position outside the partition fails and rebuilds.
        config.AutoOffsetReset = AutoOffsetReset.Error;
        // The end of the committed data: the catch-up rule.
        config.EnablePartitionEof = true;
        return config;
    }

    /// <inheritdoc />
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.Run(async () =>
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ConsumeAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // 1, 2, 4 ... 60 s, for restarts in a row as well.
                var delay = TimeSpan.FromSeconds(Math.Min(MaxDelay.TotalSeconds, Math.Pow(2, Math.Min(_failures++, 6))));
                progress.SetError(ex.Message);
                if (ex is RestartException)
                    logger.LogWarning(ex.InnerException, "{Reason} Restarting the state topic reader in {Delay} s.", ex.Message, delay.TotalSeconds);
                else
                    logger.LogError(ex, "The state topic reader failed ({Error}); restarting in {Delay} s.", ex.Message, delay.TotalSeconds);
                await Delay(delay, stoppingToken);
            }
        }
    }, stoppingToken);

    private static async Task Delay(TimeSpan delay, CancellationToken ct)
    {
        try
        {
            await Task.Delay(delay, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Stopping.
        }
    }

    private async Task ConsumeAsync(CancellationToken ct)
    {
        progress.Restart();

        _topicError = null;
        var config = CreateConsumerConfig();
        _requestTimeout = BrokerTimeout + TimeSpan.FromMilliseconds(config.FetchWaitMaxMs ?? 500);
        using var consumer = new ConsumerBuilder<string?, byte[]?>(config)
            .SetLogHandler(_connection.OnLog)
            .SetErrorHandler((client, error) =>
            {
                _connection.OnError(client, error);
                if (IsTopicGone(error.Code))
                    Volatile.Write(ref _topicError, error);
            })
            .Build();
        try
        {
            // On the consumer's connection, with its login and its handlers; disposed before the consumer.
            using var admin = new DependentAdminClientBuilder(consumer.Handle).Build();
            await ReadAsync(consumer, admin, ct);
        }
        finally
        {
            consumer.Close();
        }
    }

    /// <summary>Reads until cancelled or until a failure restarts the reader.</summary>
    private async Task ReadAsync(IConsumer<string?, byte[]?> consumer, IAdminClient admin, CancellationToken ct)
    {
        var topics = new Dictionary<string, TopicState>(StringComparer.Ordinal);
        // The assigned use cases whose topic is not read yet, each looked for at once.
        var waiting = new Dictionary<Guid, Lookup>();
        var known = await LoadUseCasesAsync(ct);
        var version = assignedUseCases.Version;
        Follow(consumer, topics, waiting, known, await assignedUseCases.GetAsync(ct));
        ErrorCode? lastError = null;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var added = false;
            foreach (var (useCase, deleted) in useCases.TakeChanged())
            {
                if (deleted)
                {
                    known.Remove(useCase);
                    await ForgetAsync(consumer, topics, waiting, useCase, ct);
                }
                else
                    added |= known.Add(useCase);
            }
            if (added || assignedUseCases.Version != version)
            {
                version = assignedUseCases.Version;
                Follow(consumer, topics, waiting, known, await assignedUseCases.GetAsync(ct));
            }
            var now = DateTime.UtcNow;
            var due = waiting.Where(w => now >= w.Value.Next).Select(w => w.Key).ToList();
            if (due.Count > 0)
            {
                await AssignAsync(consumer, admin, topics, waiting, due, ct);
                _connection.Reachable();
            }
            progress.SetListed();

            ConsumeResult<string?, byte[]?>? first;
            try
            {
                first = consumer.Consume(TimeSpan.FromSeconds(1));
            }
            catch (ConsumeException ex) when (!ex.Error.IsFatal)
            {
                if (ex.Error.Code is ErrorCode.Local_AutoOffsetReset or ErrorCode.OffsetOutOfRange or ErrorCode.Local_LogTruncation)
                    throw new RestartException($"A read position is outside its partition ({ex.Error.Reason}).", ex);
                if (IsTopicGone(ex.Error.Code))
                    throw new RestartException($"An assigned topic is gone ({ex.Error.Reason}).", ex);
                // Logged once in a row.
                if (lastError != ex.Error.Code)
                    logger.LogWarning("Reading the state topics: {Reason}.", ex.Error.Reason);
                lastError = ex.Error.Code;
                continue;
            }
            // A deleted topic reaches only the error handler, once the client gives up waiting for it
            // (topic.metadata.propagation.max.ms).
            if (Interlocked.Exchange(ref _topicError, null) is { } gone)
                throw new RestartException($"An assigned topic is gone ({gone.Reason}).");
            lastError = null;
            if (first is null)
            {
                // Commit markers and aborted messages consumed after the last batch move the position too.
                foreach (var topic in topics.Values.Where(t => !t.AtEnd).ToList())
                {
                    if (FetchedEnd(consumer, topic.Name) is { } end)
                        await AtEndAsync(consumer, topic, end, ct);
                }
                continue;
            }

            _connection.Reachable();
            if (!first.IsPartitionEOF)
            {
                var (batch, eof) = ReadBatch(consumer, first);
                var read = await ApplyAsync(consumer, topics, batch, ct);
                // The end event comes only with the next, empty fetch answer; the fetched end tells now.
                foreach (var topic in read.Where(t => t.Name != eof?.Topic))
                {
                    if (FetchedEnd(consumer, topic.Name) is { } end)
                        await AtEndAsync(consumer, topic, end, ct);
                }
                first = eof;
            }
            if (first is not null && topics.TryGetValue(first.Topic, out var atEnd))
                await AtEndAsync(consumer, atEnd, first.Offset.Value, ct);
        }
    }

    /// <summary>
    /// The use cases whose topics the reader reads: those the use case projection holds and those with
    /// a stored position, with the reports since the service started on top. Takes the deleted use
    /// cases not cleaned up yet, or with a stored position, out first.
    /// </summary>
    private async Task<HashSet<Guid>> LoadUseCasesAsync(CancellationToken ct)
    {
        var reported = useCases.TakeAll();
        HashSet<Guid> known, deleted, uncleaned, positioned;
        await using (var scope = scopes.CreateAsyncScope())
        {
            known = (await scope.ServiceProvider.GetRequiredService<IUseCaseCatalog>().GetUseCasesAsync(ct)).Select(u => u.UseCaseId).ToHashSet();
            positioned = (await scope.ServiceProvider.GetRequiredService<IConsumerCheckpointStore>().LoadAll(ct))
                .Select(c => UseCaseOf(c.Topic))
                .Where(u => u != Guid.Empty)
                .ToHashSet();
            var deletedUseCases = scope.ServiceProvider.GetRequiredService<IDeletedUseCaseStore>();
            deleted = (await deletedUseCases.Deleted(ct)).ToHashSet();
            uncleaned = (await deletedUseCases.List(ct)).Select(d => d.UseCaseId).ToHashSet();
        }
        known.UnionWith(positioned);

        // A report is newer than what the database holds: the projection's transaction may not have committed.
        foreach (var (useCase, isDeleted) in reported)
        {
            if (isDeleted)
            {
                deleted.Add(useCase);
                uncleaned.Add(useCase);
            }
            else
            {
                deleted.Remove(useCase);
                uncleaned.Remove(useCase);
                known.Add(useCase);
            }
        }
        known.ExceptWith(deleted);

        foreach (var useCase in deleted.Where(u => uncleaned.Contains(u) || positioned.Contains(u)))
            await TakeOutAsync(useCase, ct);
        return known;
    }

    /// <summary>
    /// Waits for the topics of the known use cases that are assigned and not read yet, and stops reading
    /// the use cases no longer assigned. What such a use case holds and its checkpoint stay, so it is
    /// read on from there once it is assigned again.
    /// </summary>
    private void Follow(IConsumer<string?, byte[]?> consumer, Dictionary<string, TopicState> topics,
        Dictionary<Guid, Lookup> waiting, HashSet<Guid> known, IReadOnlySet<Guid> assigned)
    {
        foreach (var topic in topics.Values.Where(t => !assigned.Contains(t.UseCaseId)).ToList())
        {
            topics.Remove(topic.Name);
            consumer.IncrementalUnassign([new TopicPartition(topic.Name, 0)]);
            progress.Remove(topic.UseCaseId);
            logger.LogInformation("Use case {UseCaseId} is no longer assigned to the service; the reader no longer reads {Topic} and keeps what it read.",
                topic.UseCaseId, topic.Name);
        }
        foreach (var useCase in waiting.Keys.Where(u => !assigned.Contains(u)).ToList())
            waiting.Remove(useCase);
        foreach (var useCase in known.Where(assigned.Contains))
        {
            if (!topics.ContainsKey(GraphTopics.Current(useCase)))
                waiting.TryAdd(useCase, new Lookup());
        }
    }

    /// <summary>Stops reading the topic of a deleted use case, then takes the use case out.</summary>
    private async Task ForgetAsync(
        IConsumer<string?, byte[]?> consumer, Dictionary<string, TopicState> topics, Dictionary<Guid, Lookup> waiting, Guid useCase, CancellationToken ct)
    {
        waiting.Remove(useCase);
        var name = GraphTopics.Current(useCase);
        if (topics.Remove(name))
        {
            consumer.IncrementalUnassign([new TopicPartition(name, 0)]);
            logger.LogInformation("Use case {UseCaseId} was deleted; the reader no longer reads {Topic}.", useCase, name);
        }
        await TakeOutAsync(useCase, ct);
    }

    /// <summary>
    /// Takes a deleted use case out of the graph and off its boards (<see cref="UseCaseCleanup"/>), then
    /// deletes its checkpoint, so a use case created again under the id is rebuilt from the start.
    /// </summary>
    private async Task TakeOutAsync(Guid useCase, CancellationToken ct)
    {
        progress.Remove(useCase);
        await cleanup.CleanUpAsync(useCase, ct);
        await using (var scope = scopes.CreateAsyncScope())
        {
            var checkpoints = scope.ServiceProvider.GetRequiredService<IConsumerCheckpointStore>();
            var name = GraphTopics.Current(useCase);
            if (await checkpoints.Load(name, ct) is { } checkpoint)
                await checkpoints.Delete(name, checkpoint.NextOffset, checkpoint.Generation, ct);
        }
        rebuildChanges.Take(useCase);
        Saved();
    }

    /// <summary>
    /// <paramref name="first"/> and what is fetched after it, without waiting, up to
    /// <see cref="BatchSize"/> messages or <see cref="MaxBatchBytes"/>; and the end of a partition if
    /// it was read, which ends the batch.
    /// </summary>
    private static (List<ConsumeResult<string?, byte[]?>> Batch, ConsumeResult<string?, byte[]?>? Eof) ReadBatch(
        IConsumer<string?, byte[]?> consumer, ConsumeResult<string?, byte[]?> first)
    {
        var batch = new List<ConsumeResult<string?, byte[]?>> { first };
        long bytes = first.Message.Value?.Length ?? 0;
        while (batch.Count < BatchSize && bytes < MaxBatchBytes)
        {
            ConsumeResult<string?, byte[]?>? next;
            try
            {
                next = consumer.Consume(TimeSpan.Zero);
            }
            catch (ConsumeException)
            {
                // The next blocking Consume reports it.
                break;
            }
            if (next is null)
                break;
            if (next.IsPartitionEOF)
                return (batch, next);
            batch.Add(next);
            bytes += next.Message.Value?.Length ?? 0;
        }
        return (batch, null);
    }

    /// <summary>
    /// Applies a batch, which may span several topics, and moves the positions past what was applied;
    /// returns its topics. A failure restarts the reader after the positions are moved.
    /// </summary>
    private async Task<List<TopicState>> ApplyAsync(IConsumer<string?, byte[]?> consumer,
        Dictionary<string, TopicState> topics, List<ConsumeResult<string?, byte[]?>> batch, CancellationToken ct)
    {
        // A topic no longer assigned (its use case was deleted) is not applied.
        batch = batch.Where(result => topics.ContainsKey(result.Topic)).ToList();
        if (batch.Count == 0)
            return [];

        var touched = batch.Select(result => topics[result.Topic]).Distinct().ToList();
        var readings = touched.ToDictionary(
            topic => topic.UseCaseId, topic => new UseCaseReading(topic.Generation, topic.Rebuilding));
        var messages = batch.Select(ToMessage).ToList();
        // Read past the end: not caught up until the saved position reaches the end again.
        foreach (var topic in touched)
            Report(consumer, topic, caughtUp: false);

        BatchResult result;
        await using (var scope = scopes.CreateAsyncScope())
        {
            result = await scope.ServiceProvider.GetRequiredService<GraphChangesHandler>().Handle(messages, readings, ct);

            var checkpoints = scope.ServiceProvider.GetRequiredService<IConsumerCheckpointStore>();
            foreach (var (name, _, next) in BatchProgress.Checkpoints(messages, result.Handled))
            {
                var topic = topics[name];
                await checkpoints.Move(name, topic.Next, topic.Generation, topic.Rebuilding, next, endRebuild: false, ConsumerGroup, ct);
                (topic.Next, topic.Read, topic.AtEnd) = (next, true, false);
                StoreForMonitoring(consumer, name, next);
            }
        }

        foreach (var topic in touched)
            Report(consumer, topic, caughtUp: false);

        if (result.Failure is not null)
        {
            var failed = messages[result.Handled];
            throw new InvalidOperationException($"Applying {failed.Topic}@{failed.Offset} failed.", result.Failure);
        }
        Saved();
        return touched;
    }

    /// <summary>
    /// The end of the topic if the reader has consumed up to the high watermark of the last fetch answer
    /// (with <c>read_committed</c> reachable only without an open transaction); otherwise null.
    /// </summary>
    private static long? FetchedEnd(IConsumer<string?, byte[]?> consumer, string topic)
    {
        var partition = new TopicPartition(topic, 0);
        var high = consumer.GetWatermarkOffsets(partition).High;
        var position = consumer.Position(partition);
        return !high.IsSpecial && !position.IsSpecial && position.Value == high.Value ? high.Value : null;
    }

    /// <summary>
    /// The end of the committed data of a topic. A rebuild that has read a message ends: what the use
    /// case holds in a lower generation is taken out, then the end is saved as the position and the
    /// clients are told once if the rebuild changed anything. One that has read nothing keeps the use
    /// case, if it holds anything, and reads on: an empty topic never replaces data. Otherwise the end
    /// is saved as the position if it is not yet, past the commit markers and aborted messages after
    /// the last message. Caught up once the end is the saved position.
    /// </summary>
    private async Task AtEndAsync(IConsumer<string?, byte[]?> consumer, TopicState topic, long end, CancellationToken ct)
    {
        // The end event of an end the reader has taken already.
        if (topic.AtEnd && topic.Next == end)
            return;
        topic.AtEnd = true;

        await using var scope = scopes.CreateAsyncScope();
        var checkpoints = scope.ServiceProvider.GetRequiredService<IConsumerCheckpointStore>();
        if (topic.Rebuilding)
        {
            if (!topic.Read && await scope.ServiceProvider.GetRequiredService<IInstanceRepository>().HoldsAny(topic.UseCaseId, ct))
            {
                logger.LogWarning("{Topic} holds no message; use case {UseCaseId} is kept until it does.", topic.Name, topic.UseCaseId);
                progress.Set(topic.UseCaseId, topic.Next, 0, rebuilding: true, caughtUp: false);
                return;
            }

            var removed = await removal.TakeOutAsync(topic.UseCaseId, below: topic.Generation, ct, notify: false);
            await checkpoints.Move(topic.Name, topic.Next, topic.Generation, rebuilding: true, end, endRebuild: true, ConsumerGroup, ct);
            (topic.Rebuilding, topic.Next) = (false, end);

            var changed = rebuildChanges.Take(topic.UseCaseId);
            if (changed || removed.Instances > 0 || removed.Relations > 0)
                notifier.NotifyChanged(topic.UseCaseId);
            logger.LogInformation(
                "Rebuilt use case {UseCaseId} from {Topic} in generation {Generation}; it let go of {Instances} instances and {Relations} relations the topic no longer holds.",
                topic.UseCaseId, topic.Name, topic.Generation, removed.Instances, removed.Relations);
        }
        else if (topic.Next != end)
        {
            // Only commit markers and aborted messages lie between.
            await checkpoints.Move(topic.Name, topic.Next, topic.Generation, rebuilding: false, end, endRebuild: false, ConsumerGroup, ct);
            topic.Next = end;
        }
        StoreForMonitoring(consumer, topic.Name, end);
        Report(consumer, topic, caughtUp: true);
        Saved();
    }

    /// <summary>
    /// Assigns the topics of the due use cases that exist, each at its stored position if the topic id
    /// is the stored one, or at its start with a rebuild begun in the database. A use case whose topic
    /// does not exist stops waiting until the next answer of the assigned use cases.
    /// </summary>
    private async Task AssignAsync(IConsumer<string?, byte[]?> consumer, IAdminClient admin,
        Dictionary<string, TopicState> topics, Dictionary<Guid, Lookup> waiting, List<Guid> due, CancellationToken ct)
    {
        var descriptions = await DescribeAsync(admin, due.Select(GraphTopics.Current).ToList(), _requestTimeout);

        await using var scope = scopes.CreateAsyncScope();
        var checkpoints = scope.ServiceProvider.GetRequiredService<IConsumerCheckpointStore>();
        var instances = scope.ServiceProvider.GetRequiredService<IInstanceRepository>();
        var assign = new List<TopicPartitionOffset>();
        var atEnd = new List<TopicState>();
        foreach (var useCase in due.Order())
        {
            var name = GraphTopics.Current(useCase);
            var lookup = waiting[useCase];
            var checkpoint = await checkpoints.Load(name, ct);
            if (descriptions.GetValueOrDefault(name) is not { } description)
            {
                // Gone since the broker listed it; what the use case holds stays.
                logger.LogInformation("{Topic} does not exist; the reader reads it once the broker lists it again.", name);
                waiting.Remove(useCase);
                progress.Remove(useCase);
                continue;
            }
            var partition = new TopicPartition(name, 0);
            if (Watermarks(consumer, partition, _requestTimeout) is not var (first, end))
            {
                // E.g. a topic just created whose partition has no leader yet, or one deleted meanwhile.
                logger.LogDebug("The offsets of {Topic} cannot be read yet.", name);
                LookLater(lookup);
                continue;
            }
            if (description.Partitions.Count != GraphTopics.Partitions)
                logger.LogError("{Topic} has {Count} partitions; the reader reads partition 0 only.", name, description.Partitions.Count);

            var topic = new TopicState(name, useCase);
            var topicId = TopicIdOf(description);
            var reason = checkpoint is null ? "no position is stored"
                : checkpoint.TopicId != topicId ? $"the topic was recreated (id {topicId ?? "none"}, stored {checkpoint.TopicId ?? "none"})"
                : checkpoint.NextOffset < first || checkpoint.NextOffset > end ? $"the stored position {checkpoint.NextOffset} is outside the partition ({first} to {end})"
                : checkpoint.NextOffset < end && await ExpiredRetentionAsync(consumer, admin, partition, checkpoint.NextOffset) is { } retention
                    ? $"unread messages from {checkpoint.NextOffset} on are older than {DeleteRetention} ({retention}), so compaction may have removed tombstones among them"
                : null;

            if (reason is null)
            {
                // An interrupted rebuild resumes: it saved only what it applied.
                (topic.Next, topic.Generation, topic.Rebuilding) = (checkpoint!.NextOffset, checkpoint.Generation, checkpoint.Rebuilding);
                topic.Read = checkpoint.NextOffset > first;
                if (topic.Rebuilding)
                {
                    logger.LogInformation("Resuming the rebuild of use case {UseCaseId} from {Topic} at {Offset}.", topic.UseCaseId, name, topic.Next);
                    // What it changed before is not known here: its end tells the clients either way.
                    rebuildChanges.Changed(topic.UseCaseId);
                }
            }
            else
            {
                logger.Log(checkpoint is null ? LogLevel.Information : LogLevel.Warning,
                    "Rebuilding use case {UseCaseId} from {Topic}: {Reason}.", topic.UseCaseId, name, reason);
                var generation = 1 + Math.Max(checkpoint?.Generation ?? 0, await instances.HighestGeneration(topic.UseCaseId, ct));
                await checkpoints.StartRebuild(name, topicId, first, generation, checkpoint, ConsumerGroup, ct);
                (topic.Next, topic.Generation, topic.Rebuilding, topic.Read) = (first, generation, true, false);
                rebuildChanges.Take(topic.UseCaseId);
            }
            topics[name] = topic;
            waiting.Remove(useCase);
            assign.Add(new TopicPartitionOffset(partition, topic.Next));
            progress.Set(topic.UseCaseId, topic.Next, end - topic.Next, topic.Rebuilding, caughtUp: false);
            if (topic.Next == end)
                atEnd.Add(topic);
        }

        if (assign.Count > 0)
        {
            consumer.IncrementalAssign(assign);
            logger.LogInformation("The state topic reader reads {Positions}.", string.Join(", ", assign));
        }
        // Nothing to read: the end event would come only when the broker gives up waiting for data.
        foreach (var topic in atEnd)
            await AtEndAsync(consumer, topic, topic.Next, ct);
    }

    /// <summary>Looks at the topic again after its delay, and doubles the delay up to 60 s.</summary>
    private static void LookLater(Lookup lookup)
    {
        lookup.Next = DateTime.UtcNow + lookup.Delay;
        lookup.Delay = TimeSpan.FromSeconds(Math.Min(MaxDelay.TotalSeconds, lookup.Delay.TotalSeconds * 2));
    }

    /// <summary>
    /// The topic's <see cref="DeleteRetention"/> in ms if a message from <paramref name="next"/> on is
    /// older than it: compaction may have removed tombstones the reader has not read. Null if every such
    /// message is newer, if the setting or the offset cannot be read (logged), or if it reaches back
    /// before 1970.
    /// </summary>
    private async Task<long?> ExpiredRetentionAsync(IConsumer<string?, byte[]?> consumer, IAdminClient admin, TopicPartition partition, long next)
    {
        if (await DeleteRetentionAsync(admin, partition.Topic) is not { } retention)
            return null;
        var since = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - retention;
        if (since <= 0)
            return null;
        long first;
        try
        {
            // The first offset with a timestamp at or after since; the end (-1) if every message is older.
            first = consumer.OffsetsForTimes([new TopicPartitionTimestamp(partition, new Timestamp(since, TimestampType.CreateTime))], _requestTimeout)
                .Single().Offset.Value;
        }
        catch (KafkaException ex)
        {
            logger.LogWarning("Finding the first message of {Topic} after {Since} failed ({Reason}); the reader cannot tell whether compaction removed tombstones it has not read.",
                partition.Topic, DateTimeOffset.FromUnixTimeMilliseconds(since), ex.Message);
            return null;
        }
        return first < 0 || next < first ? retention : null;
    }

    /// <summary>The topic's <see cref="DeleteRetention"/> in ms; null (logged) if it cannot be read.</summary>
    private async Task<long?> DeleteRetentionAsync(IAdminClient admin, string topic)
    {
        try
        {
            var described = await admin.DescribeConfigsAsync(
                [new ConfigResource { Type = ResourceType.Topic, Name = topic }], new DescribeConfigsOptions { RequestTimeout = _requestTimeout });
            if (described.Single().Entries.TryGetValue(DeleteRetention, out var entry)
                && long.TryParse(entry.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var retention))
                return retention;
            logger.LogWarning("{Topic} reports no {Setting}; the reader cannot tell whether compaction removed tombstones it has not read.", topic, DeleteRetention);
        }
        catch (KafkaException ex)
        {
            logger.LogWarning("Reading {Setting} of {Topic} failed ({Reason}); the reader cannot tell whether compaction removed tombstones it has not read.",
                DeleteRetention, topic, ex.Message);
        }
        return null;
    }

    /// <summary>The use case of a state topic.</summary>
    private static Guid UseCaseOf(string topic) => GraphTopics.TryParseCurrent(topic, out var useCase) ? useCase : Guid.Empty;

    private void Report(IConsumer<string?, byte[]?> consumer, TopicState topic, bool caughtUp) =>
        progress.Set(topic.UseCaseId, topic.Next, Pending(consumer, topic.Name, topic.Next), topic.Rebuilding, caughtUp);

    /// <summary>The reader saved: it works again.</summary>
    private void Saved()
    {
        _failures = 0;
        progress.SetError(null);
    }

    /// <summary>Stores a read position in the client, which commits it to the consumer group for monitoring only.</summary>
    private static void StoreForMonitoring(IConsumer<string?, byte[]?> consumer, string topic, long next)
    {
        try
        {
            consumer.StoreOffset(new TopicPartitionOffset(topic, 0, next));
        }
        catch (KafkaException)
        {
            // The database position is what counts.
        }
    }

    /// <summary>The client's cached end of the partition minus <paramref name="position"/>; null while it knows no end.</summary>
    private static long? Pending(IConsumer<string?, byte[]?> consumer, string topic, long position) =>
        consumer.GetWatermarkOffsets(new TopicPartition(topic, 0)).High is { IsSpecial: false } high ? high.Value - position : null;

    /// <summary>The description of each topic, by name; null for one that does not exist.</summary>
    private static async Task<Dictionary<string, TopicDescription?>> DescribeAsync(IAdminClient admin, IReadOnlyCollection<string> topics, TimeSpan timeout)
    {
        if (topics.Count == 0)
            return [];
        List<TopicDescription> described;
        try
        {
            described = (await admin.DescribeTopicsAsync(TopicCollection.OfTopicNames(topics), new DescribeTopicsOptions { RequestTimeout = timeout }))
                .TopicDescriptions;
        }
        catch (DescribeTopicsException ex) when (ex.Results.TopicDescriptions.All(d => !d.Error.IsError || d.Error.Code == ErrorCode.UnknownTopicOrPart))
        {
            described = ex.Results.TopicDescriptions;
        }
        return described.ToDictionary(d => d.Name, d => d.Error.IsError ? null : d, StringComparer.Ordinal);
    }

    /// <summary>
    /// The first and end offset of the partition, from the consumer; null if they cannot be read, e.g. no
    /// leader yet, or the topic deleted meanwhile.
    /// </summary>
    private static (long First, long End)? Watermarks(IConsumer<string?, byte[]?> consumer, TopicPartition partition, TimeSpan timeout)
    {
        try
        {
            var offsets = consumer.QueryWatermarkOffsets(partition, timeout);
            return offsets.Low.IsSpecial || offsets.High.IsSpecial ? null : (offsets.Low.Value, offsets.High.Value);
        }
        catch (KafkaException)
        {
            return null;
        }
    }

    /// <summary>The topic id; null if the topic does not exist or the id is all-zero (a broker without topic ids).</summary>
    private static string? TopicIdOf(TopicDescription? description) =>
        description?.TopicId is { } id && (id.MostSignificantBits != 0 || id.LeastSignificantBits != 0) ? id.ToString() : null;

    private static bool IsTopicGone(ErrorCode code) =>
        code is ErrorCode.UnknownTopicOrPart or ErrorCode.UnknownTopicId or ErrorCode.Local_UnknownPartition or ErrorCode.Local_UnknownTopic;

    private static ConsumedMessage ToMessage(ConsumeResult<string?, byte[]?> result) =>
        new(result.Topic, result.Partition.Value, result.Offset.Value, result.Message.Value, HeadersOf(result.Message.Headers), result.Message.Key);

    /// <summary>The headers as UTF-8 strings, the last one of each name winning.</summary>
    private static IReadOnlyDictionary<string, string> HeadersOf(Headers? headers)
    {
        var result = new Dictionary<string, string>(headers?.Count ?? 0, StringComparer.Ordinal);
        if (headers is not null)
        {
            foreach (var header in headers)
                result[header.Key] = header.GetValueBytes() is { } bytes ? Encoding.UTF8.GetString(bytes) : string.Empty;
        }
        return result;
    }
}
