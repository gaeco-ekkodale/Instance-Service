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
using Microsoft.Extensions.Options;

namespace Gaeco.Instance.Api.Messaging;

/// <summary>
/// The use cases assigned to the service in PlatformConfig. The assignment is the broker's Read right
/// of the service's client on the use case's state topic; the event router rejects changes of the
/// service for any other use case.
/// </summary>
public interface IAssignedUseCases
{
    /// <summary>The ids of the assigned use cases.</summary>
    /// <exception cref="KafkaException">The broker did not answer and no earlier answer is known.</exception>
    Task<IReadOnlySet<Guid>> GetAsync(CancellationToken ct = default);

    /// <summary>
    /// Counts the answers of the broker. The state topic reader asks again when it changes, so it
    /// follows what the requests of the API made the service ask, without asking on a timer.
    /// </summary>
    long Version { get; }
}

/// <summary>
/// <see cref="IAssignedUseCases"/> from the broker's metadata, asked with the service's login: it lists
/// only the topics the client has a right on, so the state topics in it are those of the assigned use
/// cases. A broker without login lists every topic.
/// </summary>
/// <remarks>
/// Asked only on demand, on a client of its own that is disposed after each question, so an idle
/// service keeps no connection for it. An answer is kept for <see cref="CacheDuration"/>; if the broker
/// does not answer, the last answer is kept.
/// </remarks>
public sealed class AssignedUseCases : IAssignedUseCases, IDisposable
{
    /// <summary>How long an answer of the broker is used.</summary>
    internal static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly Func<IReadOnlyList<string>> _readTopics;
    private readonly TimeProvider _time;
    private readonly ILogger<AssignedUseCases> _logger;
    private readonly SemaphoreSlim _reading = new(1, 1);

    private IReadOnlySet<Guid>? _assigned;
    private DateTimeOffset _readAt;
    private long _version;

    /// <summary>Asks the broker with the address and login of <see cref="KafkaOptions"/>.</summary>
    public AssignedUseCases(IOptions<KafkaOptions> kafkaOptions, TimeProvider time, ILogger<AssignedUseCases> logger)
        : this(() => ReadTopics(kafkaOptions.Value, logger), time, logger)
    {
    }

    /// <summary>Over the topic names <paramref name="readTopics"/> returns.</summary>
    internal AssignedUseCases(Func<IReadOnlyList<string>> readTopics, TimeProvider time, ILogger<AssignedUseCases> logger)
    {
        _readTopics = readTopics;
        _time = time;
        _logger = logger;
    }

    /// <inheritdoc />
    public long Version => Interlocked.Read(ref _version);

    /// <inheritdoc />
    public async Task<IReadOnlySet<Guid>> GetAsync(CancellationToken ct = default)
    {
        if (Fresh() is { } fresh)
            return fresh;

        await _reading.WaitAsync(ct);
        try
        {
            if (Fresh() is { } read)
                return read;

            IReadOnlySet<Guid> assigned;
            try
            {
                // The client's calls block.
                assigned = FromTopics(await Task.Run(_readTopics, ct));
            }
            catch (KafkaException ex) when (_assigned is { } last)
            {
                _logger.LogWarning("The assigned use cases cannot be read from Kafka ({Reason}); the last answer is used.", ex.Error.Reason);
                return last;
            }

            (_assigned, _readAt) = (assigned, _time.GetUtcNow());
            Interlocked.Increment(ref _version);
            return assigned;
        }
        finally
        {
            _reading.Release();
        }
    }

    /// <summary>The use cases of the state topics among <paramref name="topics"/>.</summary>
    internal static IReadOnlySet<Guid> FromTopics(IEnumerable<string> topics) =>
        topics
            .Select(topic => GraphTopics.TryParseCurrent(topic, out var useCase) ? useCase : Guid.Empty)
            .Where(useCase => useCase != Guid.Empty)
            .ToHashSet();

    private IReadOnlySet<Guid>? Fresh() =>
        _assigned is { } assigned && _time.GetUtcNow() - _readAt < CacheDuration ? assigned : null;

    /// <summary>The names of the topics the broker lists for the service's client.</summary>
    private static IReadOnlyList<string> ReadTopics(KafkaOptions kafka, ILogger logger)
    {
        var client = $"{kafka.ClientId}.assigned-usecases";
        var connection = new KafkaConnectionLog(logger, client);
        var config = new AdminClientConfig { BootstrapServers = kafka.Address, ClientId = client };
        kafka.ApplyLogin(config);
        using var admin = new AdminClientBuilder(config)
            .SetLogHandler(connection.OnLog)
            .SetErrorHandler(connection.OnError)
            .Build();

        return admin.GetMetadata(Timeout).Topics
            .Where(topic => topic.Error.Code != ErrorCode.TopicAuthorizationFailed)
            .Select(topic => topic.Topic)
            .ToList();
    }

    /// <inheritdoc />
    public void Dispose() => _reading.Dispose();
}
