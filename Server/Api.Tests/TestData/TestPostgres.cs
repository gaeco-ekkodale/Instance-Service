// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Gaeco.Instance.Api.Tests.TestData;

/// <summary>
/// One PostgreSQL in Docker for the tests that need the projections, started on first use and removed
/// when the test run ends. Every caller gets a database of its own, copied from a template that holds
/// the service's migrations.
/// </summary>
public static class TestPostgres
{
    private const string Template = "instance_template";

    private static readonly SemaphoreSlim Creating = new(1, 1);
    private static readonly Lazy<Task<PostgreSqlContainer>> Server = new(StartAsync);

    /// <summary>Creates an empty database with the service's schema and returns its connection string.</summary>
    public static async Task<string> CreateDatabaseAsync()
    {
        var server = await Server.Value;
        var name = $"t_{Guid.NewGuid():N}";

        // CREATE DATABASE fails while another one copies the same template.
        await Creating.WaitAsync();
        try
        {
            await ExecuteAsync(server.GetConnectionString(), $"CREATE DATABASE \"{name}\" TEMPLATE \"{Template}\"");
        }
        finally
        {
            Creating.Release();
        }

        // Without pooling: a test's connections end with it, and its database can be dropped.
        return new NpgsqlConnectionStringBuilder(server.GetConnectionString()) { Database = name, Pooling = false }.ConnectionString;
    }

    /// <summary>Drops a database of <see cref="CreateDatabaseAsync"/>.</summary>
    public static async Task DropDatabaseAsync(string connectionString)
    {
        var name = new NpgsqlConnectionStringBuilder(connectionString).Database;
        var server = await Server.Value;
        await ExecuteAsync(server.GetConnectionString(), $"DROP DATABASE IF EXISTS \"{name}\" WITH (FORCE)");
    }

    private static async Task<PostgreSqlContainer> StartAsync()
    {
        var server = new PostgreSqlBuilder("postgres:18")
            .WithCreateParameterModifier(parameters => parameters.HostConfig.Memory = 512L * 1024 * 1024)
            .Build();
        await server.StartAsync();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => server.DisposeAsync().AsTask().GetAwaiter().GetResult();

        await ExecuteAsync(server.GetConnectionString(), $"CREATE DATABASE \"{Template}\"");
        var template = new NpgsqlConnectionStringBuilder(server.GetConnectionString()) { Database = Template, Pooling = false }.ConnectionString;
        await using var db = new InstanceServiceDbContext(new DbContextOptionsBuilder<InstanceServiceDbContext>().UseNpgsql(template).Options);
        await db.Database.MigrateAsync();
        return server;
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
