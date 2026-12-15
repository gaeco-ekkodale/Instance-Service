// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Confluent.Kafka;
using Gaeco.Graph.Contracts;
using Gaeco.Instance.Api.Options;
using Gaeco.Instance.Domain.Models.Messaging;
using Gaeco.Instance.Infrastructure.Options;
using Microsoft.Extensions.Options;
using System.Text;

namespace Gaeco.Instance.Api.Messaging;

/// <summary>
/// Publishes the outbox of the graph changes to the service's inbox.
/// </summary>
public interface IGraphInboxProducer
{
    /// <summary>
    /// Creates the producer and initializes its transactions, unless that is done already. This aborts
    /// a transaction a crashed instance left open, which <c>read_committed</c> readers of the inbox
    /// cannot read past.
    /// </summary>
    /// <exception cref="KafkaException">The broker did not answer.</exception>
    Task InitializeAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Publishes the events of one outbox message in one Kafka transaction and returns only once it is
    /// committed. With a <see cref="OutboxMessage.BatchId"/> they are a change batch: every event
    /// carries the id, and a <see cref="BatchCompleted"/> ends the transaction. A transaction the
    /// broker asks to abort is aborted and redone, a change batch under a new batch id.
    /// </summary>
    /// <exception cref="KafkaException">
    /// The transaction was not committed, or its outcome is unknown: either way the message is to be
    /// sent again.
    /// </exception>
    Task PublishAsync(OutboxMessage message, CancellationToken cancellationToken = default);
}

/// <summary>
/// <see cref="IGraphInboxProducer"/> over a transactional Confluent producer with the fixed
/// <see cref="KafkaOptions.InboxTransactionalId"/>.
/// </summary>
/// <remarks>
/// A singleton with one caller, the outbox worker, so one transaction at a time. The worker
/// initializes the producer at its start; if that fails, the first send does.
/// <para/>
/// Errors, as in every gaeco writer:
/// <list type="bullet">
/// <item>A retriable commit error commits the same transaction again, up to
/// <see cref="CommitAttempts"/> times, without aborting: the commit may be under way.</item>
/// <item>An error that requires an abort aborts the transaction, so nothing of it is on the topic,
/// and redoes it in a new one, up to <see cref="Attempts"/> times.</item>
/// <item>A fatal error, a failed abort or commits that keep failing leave the outcome unknown: the
/// producer is disposed without aborting and the error thrown, so the message is sent again.</item>
/// </list>
/// After a failed transaction the next one starts on a new producer: an aborted transaction can leave
/// its sequence numbers behind, which would fail the next one too.
/// </remarks>
public sealed class GraphInboxProducer : IGraphInboxProducer, IDisposable
{
    /// <summary>How often the same transaction is committed after retriable errors.</summary>
    internal const int CommitAttempts = 3;

    /// <summary>How many transactions one message gets when the broker asks to abort them.</summary>
    internal const int Attempts = 3;

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly ILogger<GraphInboxProducer> _logger;

    /// <summary>The connection state of the producers, kept while they are created anew.</summary>
    private readonly KafkaConnectionLog _connection;

    private readonly ProducerConfig _config;
    private readonly Func<ProducerConfig, IProducer<string, string>> _build;
    private readonly string _topic;
    private readonly string _module;
    private readonly string _source;
    private IProducer<string, string>? _producer;

    /// <summary>
    /// Initializes a new instance of the <see cref="GraphInboxProducer"/> class.
    /// </summary>
    public GraphInboxProducer(ILogger<GraphInboxProducer> logger, IOptions<KafkaOptions> kafkaOptions)
        : this(logger, kafkaOptions, null)
    {
    }

    /// <summary>Over the producers <paramref name="build"/> creates, by default Confluent's.</summary>
    internal GraphInboxProducer(
        ILogger<GraphInboxProducer> logger, IOptions<KafkaOptions> kafkaOptions, Func<ProducerConfig, IProducer<string, string>>? build)
    {
        var kafka = kafkaOptions.Value;
        _logger = logger;
        _connection = new KafkaConnectionLog(logger, kafka.InboxTransactionalId);
        _build = build ?? (config => new ProducerBuilder<string, string>(config)
            .SetLogHandler(_connection.OnLog)
            .SetErrorHandler(_connection.OnError)
            .Build());
        _topic = kafka.GraphInbox;
        _module = kafka.Module;
        _source = kafka.ClientId ?? throw new InvalidOperationException($"{KeycloakOptions.ClientIdKey} is not set.");

        _config = new ProducerConfig
        {
            BootstrapServers = kafka.Address,
            TransactionalId = kafka.InboxTransactionalId,
            CompressionType = CompressionType.Zstd,
            // The PluginHost creates the inbox.
            AllowAutoCreateTopics = false,
        };
        KafkaOptions.LimitBuffers(_config);
        kafka.ApplyLogin(_config);
    }

    /// <inheritdoc />
    public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.Run(Producer, cancellationToken);

    /// <inheritdoc />
    public Task PublishAsync(OutboxMessage message, CancellationToken cancellationToken = default) =>
        // The transaction calls of the client block.
        Task.Run(() => Publish(message), cancellationToken);

    private void Publish(OutboxMessage message)
    {
        var batchId = message.BatchId?.ToString("D");
        for (var attempt = 1; ; attempt++)
        {
            var messages = ToKafka(message, batchId);
            var producer = Producer();
            var committing = false;
            try
            {
                producer.BeginTransaction();
                foreach (var kafkaMessage in messages)
                    producer.Produce(_topic, kafkaMessage);

                committing = true;
                Commit(producer);
                return;
            }
            catch (KafkaTxnRequiresAbortException exception) when (attempt < Attempts)
            {
                // Throws if the abort fails: then the outcome is unknown.
                Abort(producer);
                _logger.LogWarning("A graph inbox transaction was aborted and is redone: {Reason}", exception.Error.Reason);
                if (batchId is not null)
                    batchId = Guid.NewGuid().ToString();
            }
            catch (KafkaException exception) when (exception.Error.IsFatal || (committing && exception is KafkaRetriableException))
            {
                // The outcome is unknown: no abort, it would fail or hit a commit under way.
                Discard(producer);
                throw;
            }
            catch
            {
                TryAbort(producer);
                throw;
            }
        }
    }

    /// <summary>Commits the transaction, again after a retriable error.</summary>
    private void Commit(IProducer<string, string> producer)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                // Waits for every message; fails if one was not delivered.
                producer.CommitTransaction(Timeout);
                _connection.Reachable();
                return;
            }
            catch (KafkaRetriableException exception) when (attempt < CommitAttempts)
            {
                _logger.LogWarning("Committing a graph inbox transaction failed and is tried again: {Reason}", exception.Error.Reason);
            }
        }
    }

    /// <summary>
    /// The Kafka messages of an outbox message: its events in their order, for a change batch each
    /// with <paramref name="batchId"/> and followed by <see cref="BatchCompleted"/>.
    /// </summary>
    internal IReadOnlyList<Message<string, string>> ToKafka(OutboxMessage message, string? batchId)
    {
        var result = new List<Message<string, string>>(message.Events.Count + 1);
        InboxEvent? first = null;
        foreach (var outboxEvent in message.Events)
        {
            var body = GraphJson.DeserializeInbox(outboxEvent.Type, outboxEvent.Body)
                ?? throw new InvalidOperationException($"Outbox message {message.Id}: {outboxEvent.Type} is no inbox event.");
            if (batchId is not null)
                body = body with { BatchId = batchId };
            first ??= body;
            result.Add(ToKafka(body, outboxEvent.Id, message.CreatedAt));
        }

        if (batchId is not null && first is not null)
        {
            var completed = new BatchCompleted { UseCaseId = first.UseCaseId, Actor = first.Actor, BatchId = batchId, Mode = BatchMode.Changes };
            result.Add(ToKafka(completed, Guid.NewGuid().ToString(), message.CreatedAt));
        }

        return result;
    }

    private Message<string, string> ToKafka(InboxEvent body, string id, DateTimeOffset time)
    {
        var headers = new Headers();
        foreach (var (name, value) in GraphHeaders.Create(GraphEventTypes.Of(body), _source, id, time))
            headers.Add(name, Encoding.UTF8.GetBytes(value));

        return new Message<string, string> { Key = GraphKeys.ForInbox(_module, body), Value = GraphJson.Serialize(body), Headers = headers };
    }

    private IProducer<string, string> Producer()
    {
        if (_producer is { } producer)
            return producer;

        producer = _build(_config);
        try
        {
            producer.InitTransactions(Timeout);
            _connection.Reachable();
        }
        catch
        {
            producer.Dispose();
            throw;
        }

        return _producer = producer;
    }

    /// <summary>Aborts the transaction, so it does not hold back the inbox, and drops the producer.</summary>
    /// <exception cref="KafkaException">The abort failed.</exception>
    private void Abort(IProducer<string, string> producer)
    {
        try
        {
            producer.AbortTransaction(Timeout);
        }
        finally
        {
            Discard(producer);
        }
    }

    /// <summary>
    /// <see cref="Abort"/> after an error that is thrown instead. If the abort fails, e.g. because the
    /// producer was fenced, the next producer's initialization aborts the transaction.
    /// </summary>
    private void TryAbort(IProducer<string, string> producer)
    {
        try
        {
            Abort(producer);
        }
        catch (KafkaException exception)
        {
            _logger.LogWarning("Aborting a graph inbox transaction failed: {Reason}", exception.Error.Reason);
        }
    }

    private void Discard(IProducer<string, string> producer)
    {
        producer.Dispose();
        _producer = null;
    }

    /// <inheritdoc />
    public void Dispose() => _producer?.Dispose();
}
