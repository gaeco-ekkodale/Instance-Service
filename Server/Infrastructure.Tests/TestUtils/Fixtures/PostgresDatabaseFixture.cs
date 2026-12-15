// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Docker.DotNet;
using Docker.DotNet.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gaeco.Instance.Infrastructure.Tests.TestUtils.Fixtures;

/// <summary>
/// A database of its own with the service's migrations applied, on one throwaway Postgres in Docker
/// that the whole test run shares and removes at its end.
/// </summary>
/// <remarks>
/// As a class fixture, one database per test class; <see cref="CreateDatabaseAsync"/> gives a test a
/// database of its own. Each is copied from a template that holds the migrations.
/// </remarks>
public sealed class PostgresDatabaseFixture : IAsyncLifetime
{
    private const string Image = "postgres";
    private const string Tag = "18";
    private const string Password = "password";
    private const string Template = "instance_template";

    private static readonly SemaphoreSlim Creating = new(1, 1);
    private static readonly Lazy<Task<string>> Server = new(StartAsync);

    /// <summary>The connection string of the database.</summary>
    public string ConnectionString { get; private set; } = string.Empty;

    /// <summary>A new context on the database; the caller disposes it.</summary>
    public InstanceServiceDbContext CreateContext() => CreateContext(ConnectionString);

    /// <summary>A new context on the database of <paramref name="connectionString"/>; the caller disposes it.</summary>
    public static InstanceServiceDbContext CreateContext(string connectionString) =>
        new(new DbContextOptionsBuilder<InstanceServiceDbContext>().UseNpgsql(connectionString).Options);

    /// <inheritdoc />
    public async ValueTask InitializeAsync() => ConnectionString = await CreateDatabaseAsync();

    /// <inheritdoc />
    public async ValueTask DisposeAsync() => await DropDatabaseAsync(ConnectionString);

    /// <summary>Creates an empty database with the service's schema and returns its connection string.</summary>
    public static async Task<string> CreateDatabaseAsync()
    {
        var server = await Server.Value;
        var name = $"t_{Guid.NewGuid():N}";

        // CREATE DATABASE fails while another one copies the same template.
        await Creating.WaitAsync();
        try
        {
            await ExecuteAsync(server, $"CREATE DATABASE \"{name}\" TEMPLATE \"{Template}\"");
        }
        finally
        {
            Creating.Release();
        }

        // Without pooling: a test's connections end with it, and its database can be dropped.
        return new NpgsqlConnectionStringBuilder(server) { Database = name, Pooling = false }.ConnectionString;
    }

    /// <summary>Drops a database of <see cref="CreateDatabaseAsync"/>.</summary>
    public static async Task DropDatabaseAsync(string connectionString)
    {
        if (string.IsNullOrEmpty(connectionString))
            return;

        var name = new NpgsqlConnectionStringBuilder(connectionString).Database;
        await ExecuteAsync(await Server.Value, $"DROP DATABASE IF EXISTS \"{name}\" WITH (FORCE)");
    }

    /// <summary>Starts the server, removed when the test run ends, and migrates the template.</summary>
    private static async Task<string> StartAsync()
    {
        using var docker = DockerClient();
        await docker.Images.CreateImageAsync(new ImagesCreateParameters { FromImage = $"{Image}:{Tag}" }, null, new Progress<JSONMessage>());
        var container = await docker.Containers.CreateContainerAsync(new CreateContainerParameters
        {
            Image = $"{Image}:{Tag}",
            Env = [$"POSTGRES_PASSWORD={Password}"],
            HostConfig = new HostConfig { PublishAllPorts = true, Memory = 512L * 1024 * 1024 }
        });
        AppDomain.CurrentDomain.ProcessExit += (_, _) => RemoveAsync(container.ID).GetAwaiter().GetResult();
        await docker.Containers.StartContainerAsync(container.ID, new ContainerStartParameters());

        var inspected = await docker.Containers.InspectContainerAsync(container.ID);
        var port = inspected.NetworkSettings.Ports["5432/tcp"][0].HostPort;
        var server = $"Host=localhost;Port={port};Database=postgres;Username=postgres;Password={Password};GSS Encryption Mode=Disable;Pooling=false";

        // The entrypoint restarts the server once after creating the database.
        var until = DateTime.UtcNow.AddSeconds(60);
        for (var ready = 0; ready < 3;)
        {
            try
            {
                await using var connection = new NpgsqlConnection(server);
                await connection.OpenAsync();
                ready++;
            }
            catch when (DateTime.UtcNow < until)
            {
                ready = 0;
            }
            await Task.Delay(500);
        }

        await ExecuteAsync(server, $"CREATE DATABASE \"{Template}\"");
        await using var context = CreateContext(new NpgsqlConnectionStringBuilder(server) { Database = Template }.ConnectionString);
        await context.Database.MigrateAsync();
        return server;
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task RemoveAsync(string containerId)
    {
        using var docker = DockerClient();
        await docker.Containers.RemoveContainerAsync(containerId, new ContainerRemoveParameters { Force = true, RemoveVolumes = true });
    }

    private static DockerClient DockerClient() =>
        new DockerClientConfiguration(new Uri(Environment.OSVersion.Platform == PlatformID.Win32NT
            ? "npipe://./pipe/docker_engine"
            : "unix:///var/run/docker.sock")).CreateClient();
}
