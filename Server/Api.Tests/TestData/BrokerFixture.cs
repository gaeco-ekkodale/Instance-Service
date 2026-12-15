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
using Confluent.Kafka.Admin;
using DotNet.Testcontainers.Builders;
using Gaeco.Instance.Api.Options;
using Gaeco.Instance.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.Kafka;
using Testcontainers.PostgreSql;

namespace Gaeco.Instance.Api.Tests.TestData;

/// <summary>
/// A Kafka broker and a PostgreSQL database with the service's migrations, for the tests that need
/// real transactions; the tests are skipped without Docker.
/// </summary>
public sealed class BrokerFixture : IAsyncLifetime
{
    /// <summary>The database <see cref="CreateDatabaseAsync"/> copies.</summary>
    private const string Template = "instance_template";

    private KafkaContainer? _kafka;
    private PostgreSqlContainer? _postgres;

    /// <summary>Why the tests are skipped, or null.</summary>
    public string? SkipReason { get; private set; }

    /// <summary>The bootstrap address of the broker.</summary>
    public string Address => _kafka!.GetBootstrapAddress();

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        try
        {
            // Capped, so the tests leave room for whatever else runs on the host.
            _kafka = new KafkaBuilder("apache/kafka:3.7.2")
                .WithEnvironment("KAFKA_HEAP_OPTS", "-Xms256m -Xmx512m")
                .WithCreateParameterModifier(parameters => parameters.HostConfig.Memory = 1024L * 1024 * 1024)
                .Build();
            _postgres = new PostgreSqlBuilder("postgres:18")
                .WithCreateParameterModifier(parameters => parameters.HostConfig.Memory = 512L * 1024 * 1024)
                .Build();
            await Task.WhenAll(_kafka.StartAsync(), _postgres.StartAsync());
        }
        catch (DockerUnavailableException exception)
        {
            SkipReason = $"Docker is not available: {exception.Message}";
            return;
        }

        await using (var db = Database())
            await db.Database.MigrateAsync();

        await ExecuteAsync(ConnectionString, $"CREATE DATABASE \"{Template}\"");
        await using (var template = new InstanceServiceDbContext(new DbContextOptionsBuilder<InstanceServiceDbContext>()
            .UseNpgsql(ConnectionStringOf(Template)).Options))
            await template.Database.MigrateAsync();
    }

    /// <summary>
    /// Creates a database of its own with the service's migrations, e.g. for a reader that must see no
    /// other test's read positions, and returns its connection string.
    /// </summary>
    public async Task<string> CreateDatabaseAsync()
    {
        var name = $"t_{Guid.NewGuid():N}";
        await ExecuteAsync(ConnectionString, $"CREATE DATABASE \"{name}\" TEMPLATE \"{Template}\"");
        return ConnectionStringOf(name);
    }

    /// <summary>A database on the test server; without pooling, so no connection keeps the template busy.</summary>
    private string ConnectionStringOf(string database) =>
        new NpgsqlConnectionStringBuilder(ConnectionString) { Database = database, Pooling = false }.ConnectionString;

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_kafka is not null)
            await _kafka.DisposeAsync();
        if (_postgres is not null)
            await _postgres.DisposeAsync();
    }

    /// <summary>Skips the test without Docker.</summary>
    public void SkipWithoutDocker() => Assert.SkipWhen(SkipReason is not null, SkipReason ?? string.Empty);

    /// <summary>
    /// The service's options against the test broker, without login, as a module of its own: its
    /// inbox and transactional id are no other test's.
    /// </summary>
    public KafkaOptions Options() => new() { Address = Address, ClientId = $"app-t{Guid.NewGuid():N}" };

    /// <summary>The connection string of the test database.</summary>
    public string ConnectionString => _postgres!.GetConnectionString();

    /// <summary>A new context on the test database.</summary>
    public InstanceServiceDbContext Database() =>
        new(new DbContextOptionsBuilder<InstanceServiceDbContext>().UseNpgsql(ConnectionString).Options);

    /// <summary>An admin client of the test broker.</summary>
    public IAdminClient Admin() => new AdminClientBuilder(new AdminClientConfig { BootstrapServers = Address }).Build();

    /// <summary>Creates a topic of one partition; <paramref name="configs"/> are its settings.</summary>
    public async Task CreateTopicAsync(string topic, Dictionary<string, string>? configs = null)
    {
        using var admin = Admin();
        await admin.CreateTopicsAsync(
            [new TopicSpecification { Name = topic, NumPartitions = 1, ReplicationFactor = 1, Configs = configs ?? [] }]);
    }

    /// <summary>Deletes a topic and creates it again, with a new topic id.</summary>
    public async Task RecreateTopicAsync(string topic)
    {
        using var admin = Admin();
        await admin.DeleteTopicsAsync([topic]);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await CreateTopicAsync(topic);
                return;
            }
            catch (CreateTopicsException) when (attempt < 50)
            {
                // The deletion is still going on.
                await Task.Delay(200);
            }
        }
    }

    /// <summary>The id of a topic.</summary>
    public async Task<string> TopicIdAsync(string topic)
    {
        using var admin = Admin();
        var described = await admin.DescribeTopicsAsync(TopicCollection.OfTopicNames([topic]));
        return described.TopicDescriptions.Single().TopicId.ToString();
    }

    /// <summary>
    /// Writes the messages, keyed, in one transaction as a single writer does; with
    /// <paramref name="abort"/> the transaction is aborted instead.
    /// </summary>
    public void ProduceTransaction(string topic, bool abort, params string[] keys)
    {
        using var producer = new ProducerBuilder<string, string>(new ProducerConfig
        {
            BootstrapServers = Address,
            TransactionalId = $"test-{Guid.NewGuid():N}",
        }).Build();
        producer.InitTransactions(TimeSpan.FromSeconds(30));
        producer.BeginTransaction();
        foreach (var key in keys)
            producer.Produce(topic, new Message<string, string> { Key = key, Value = "{}" });
        if (abort)
        {
            // On the broker before the abort, which would otherwise drop them unsent.
            producer.Flush(TimeSpan.FromSeconds(30));
            producer.AbortTransaction(TimeSpan.FromSeconds(30));
        }
        else
            producer.CommitTransaction(TimeSpan.FromSeconds(30));
    }

    /// <summary>Everything a reader with <paramref name="isolation"/> gets from the topic, up to its end.</summary>
    public List<ConsumeResult<string?, string?>> ReadAll(string topic, IsolationLevel isolation = IsolationLevel.ReadCommitted)
    {
        using var consumer = new ConsumerBuilder<string?, string?>(new ConsumerConfig
        {
            BootstrapServers = Address,
            GroupId = $"test-{Guid.NewGuid():N}",
            IsolationLevel = isolation,
            AutoOffsetReset = AutoOffsetReset.Earliest,
            EnablePartitionEof = true,
        }).Build();
        consumer.Assign(new TopicPartitionOffset(topic, 0, Offset.Beginning));

        var read = new List<ConsumeResult<string?, string?>>();
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline)
        {
            var result = consumer.Consume(TimeSpan.FromSeconds(1));
            if (result is null)
                continue;
            if (result.IsPartitionEOF)
                break;
            read.Add(result);
        }

        return read;
    }

    /// <summary>A topic name no other test uses.</summary>
    public static string Unique(string prefix) => $"{prefix}{Guid.NewGuid():N}";
}

/// <summary>The tests that share one <see cref="BrokerFixture"/>.</summary>
[CollectionDefinition(nameof(BrokerCollection))]
public sealed class BrokerCollection : ICollectionFixture<BrokerFixture>;
