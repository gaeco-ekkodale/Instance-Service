// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Contracts;
using Gaeco.Access.Projection;
using Gaeco.Access.Projection.Testing;
using Gaeco.UseCase.Contracts;
using Gaeco.UseCase.Projection;
using Gaeco.UseCase.Projection.Testing;
using Gaeco.Instance.Api.Utilities.Provider;
using Gaeco.Instance.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Gaeco.Instance.Api.Tests.TestData;

/// <summary>
/// The service's DbContext on a PostgreSQL database of its own (<see cref="TestPostgres"/>) with the
/// access and use case projections and the providers reading them registered as in <c>Program.cs</c>,
/// seeded with <see cref="IAccessProjector"/> and <see cref="IUseCaseProjector"/> instead of Kafka.
/// </summary>
public sealed class AccessProjectionDatabase : IAsyncDisposable
{
    private readonly string _connectionString;

    private AccessProjectionDatabase(string connectionString, ServiceProvider services)
    {
        _connectionString = connectionString;
        Services = services;
    }

    /// <summary>The services: DbContext, projection, providers, logging.</summary>
    public ServiceProvider Services { get; }

    /// <summary>Creates the database and its schema.</summary>
    public static async Task<AccessProjectionDatabase> CreateAsync()
    {
        var connectionString = await TestPostgres.CreateDatabaseAsync();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<InstanceServiceDbContext>(o => o.UseNpgsql(connectionString));
        services.AddAccessProjection<InstanceServiceDbContext>(o =>
        {
            o.ConsumerGroup = "instance-service-tests";
            // Never connected to: no host runs the projection's consumer here.
            o.BootstrapServers = "unused:9092";
        });
        services.AddAccessProjector<InstanceServiceDbContext>();
        services.AddUseCaseProjection<InstanceServiceDbContext>(o =>
        {
            o.ConsumerGroup = "instance-service-tests";
            o.BootstrapServers = "unused:9092";
        });
        services.AddUseCaseProjector<InstanceServiceDbContext>();
        services.AddScoped<IUserGroupProvider, UserGroupProvider>();
        services.AddScoped<IAccessRightsProvider, AccessRightsProvider>();
        services.AddScoped<IUseCaseProvider, UseCaseProvider>();

        return new AccessProjectionDatabase(connectionString, services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true }));
    }

    /// <summary>Applies the events one after the other, each in a scope of its own, as the consumers do.</summary>
    /// <param name="events">Events of the <c>Gaeco.Access.Contracts</c> and <c>Gaeco.UseCase.Contracts</c> contracts.</param>
    public async Task ApplyAsync(params object[] events)
    {
        foreach (var @event in events)
        {
            await using var scope = Services.CreateAsyncScope();
            var ct = TestContext.Current.CancellationToken;
            var task = @event switch
            {
                UseCaseEvent useCase => scope.ServiceProvider.GetRequiredService<IUseCaseProjector>().ApplyAsync(useCase, ct),
                AccessEvent access => scope.ServiceProvider.GetRequiredService<IAccessProjector>().ApplyAsync(access, ct),
                _ => throw new ArgumentException($"No projection takes a {@event.GetType().Name}.", nameof(events))
            };
            await task;
        }
    }

    /// <summary>Runs <paramref name="read"/> on the access rights provider of a new scope, as one request does.</summary>
    /// <param name="read">The read.</param>
    public Task<T> ReadAsync<T>(Func<IAccessRightsProvider, Task<T>> read) => ReadAsync<IAccessRightsProvider, T>(read);

    /// <summary>Runs <paramref name="read"/> on a <typeparamref name="TService"/> of a new scope, as one request does.</summary>
    /// <param name="read">The read.</param>
    public async Task<T> ReadAsync<TService, T>(Func<TService, Task<T>> read)
        where TService : notnull
    {
        await using var scope = Services.CreateAsyncScope();
        return await read(scope.ServiceProvider.GetRequiredService<TService>());
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await Services.DisposeAsync();
        await TestPostgres.DropDatabaseAsync(_connectionString);
    }
}
