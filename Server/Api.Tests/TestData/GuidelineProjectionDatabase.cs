// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Guideline.Contracts;
using Gaeco.Guideline.Projection;
using Gaeco.Guideline.Projection.Testing;
using Gaeco.Instance.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Gaeco.Instance.Api.Tests.TestData;

/// <summary>
/// The service's DbContext on a PostgreSQL database of its own (<see cref="TestPostgres"/>) with the
/// guideline projection of the package registered as in <c>Program.cs</c>, seeded with
/// <see cref="IGuidelineProjector"/> instead of Kafka.
/// </summary>
public sealed class GuidelineProjectionDatabase : IAsyncDisposable
{
    /// <summary>The guideline topic.</summary>
    public const string Topic = "ekkodale.gaeco.core-guideline.public.guidelines";

    private readonly string _connectionString;

    private GuidelineProjectionDatabase(string connectionString, ServiceProvider services)
    {
        _connectionString = connectionString;
        Services = services;
    }

    /// <summary>The services: DbContext, projection, memory cache, logging and whatever the test added.</summary>
    public ServiceProvider Services { get; }

    /// <summary>Creates the database and its schema.</summary>
    /// <param name="configure">Adds further services, e.g. projection handlers and their dependencies.</param>
    public static async Task<GuidelineProjectionDatabase> CreateAsync(Action<IServiceCollection>? configure = null)
    {
        var connectionString = await TestPostgres.CreateDatabaseAsync();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMemoryCache();
        services.AddDbContext<InstanceServiceDbContext>(o => o.UseNpgsql(connectionString));
        services.AddGuidelineProjection<InstanceServiceDbContext>(o =>
        {
            o.ConsumerGroup = "instance-service-tests";
            // Never connected to: no host runs the projection's consumer here.
            o.BootstrapServers = "unused:9092";
        });
        services.AddGuidelineProjector<InstanceServiceDbContext>();
        configure?.Invoke(services);

        return new GuidelineProjectionDatabase(connectionString, services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true }));
    }

    /// <summary>Applies the guideline events one after the other, each in a scope of its own, as the consumer does.</summary>
    /// <param name="guidelineEvents">The events of the <c>Gaeco.Guideline.Contracts</c> contract.</param>
    public async Task ApplyAsync(params GuidelineEvent[] guidelineEvents)
    {
        foreach (var guidelineEvent in guidelineEvents)
        {
            await using var scope = Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IGuidelineProjector>()
                .ApplyAsync(guidelineEvent, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>
    /// The reader at the end of the topic: calls <see cref="IGuidelineProjectionHandler.OnCaughtUpAsync"/>
    /// of every handler in a scope and transaction of its own and saves what they changed, as the
    /// consumer does.
    /// </summary>
    public async Task CaughtUpAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InstanceServiceDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        foreach (var handler in scope.ServiceProvider.GetServices<IGuidelineProjectionHandler>())
            await handler.OnCaughtUpAsync(Topic, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>A new scope, e.g. for one request.</summary>
    public AsyncServiceScope CreateScope() => Services.CreateAsyncScope();

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await Services.DisposeAsync();
        await TestPostgres.DropDatabaseAsync(_connectionString);
    }
}
