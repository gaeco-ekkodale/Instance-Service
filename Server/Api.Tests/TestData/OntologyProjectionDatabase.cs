// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Ontology.Contracts;
using Gaeco.Ontology.Projection;
using Gaeco.Ontology.Projection.Testing;
using Gaeco.Instance.Api.Utilities.Provider;
using Gaeco.Instance.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Gaeco.Instance.Api.Tests.TestData;

/// <summary>
/// The service's DbContext on a PostgreSQL database of its own (<see cref="TestPostgres"/>) with the
/// ontology projection and the ontology provider registered as in <c>Program.cs</c>, seeded with
/// <see cref="IOntologyProjector"/> instead of Kafka.
/// </summary>
public sealed class OntologyProjectionDatabase : IAsyncDisposable
{
    private readonly string _connectionString;

    private OntologyProjectionDatabase(string connectionString, ServiceProvider services)
    {
        _connectionString = connectionString;
        Services = services;
    }

    /// <summary>The services: DbContext, projection, provider with its cache, logging.</summary>
    public ServiceProvider Services { get; }

    /// <summary>Creates the database and its schema.</summary>
    public static async Task<OntologyProjectionDatabase> CreateAsync()
    {
        var connectionString = await TestPostgres.CreateDatabaseAsync();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<InstanceServiceDbContext>(o => o.UseNpgsql(connectionString));
        services.AddOntologyProjection<InstanceServiceDbContext>(o =>
        {
            o.ConsumerGroup = "instance-service-tests";
            // Never connected to: no host runs the projection's consumer here.
            o.BootstrapServers = "unused:9092";
        });
        services.AddOntologyProjector<InstanceServiceDbContext>();
        services.AddSingleton<OntologyCache>();
        services.AddScoped<IOntologyProvider, OntologyProvider>();

        return new OntologyProjectionDatabase(connectionString, services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true }));
    }

    /// <summary>Applies the events one after the other, each in a scope of its own, as the consumer does.</summary>
    /// <param name="ontologyEvents">Upserts, or deletions for tombstones, of the <c>Gaeco.Ontology.Contracts</c> contract.</param>
    public async Task ApplyAsync(params OntologyEvent[] ontologyEvents)
    {
        foreach (var ontologyEvent in ontologyEvents)
        {
            await using var scope = Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IOntologyProjector>()
                .ApplyAsync(ontologyEvent, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>Runs <paramref name="read"/> on the provider of a new scope, as one request does.</summary>
    /// <param name="read">The read.</param>
    public async Task<T> ReadAsync<T>(Func<IOntologyProvider, Task<T>> read)
    {
        await using var scope = Services.CreateAsyncScope();
        return await read(scope.ServiceProvider.GetRequiredService<IOntologyProvider>());
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await Services.DisposeAsync();
        await TestPostgres.DropDatabaseAsync(_connectionString);
    }
}
