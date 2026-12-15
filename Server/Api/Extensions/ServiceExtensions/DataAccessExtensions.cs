// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Api.Services;
using Gaeco.Instance.Infrastructure;
using Gaeco.Instance.Infrastructure.Options;
using Gaeco.Instance.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Gremlin.Net.Driver;
using Gremlin.Net.Driver.Remote;
using Gremlin.Net.Process.Traversal;
using Gremlin.Net.Structure.IO.GraphBinary;

namespace Gaeco.Instance.Api.Extensions.ServiceExtensions;

/// <summary>
/// Extensions for data access related operations such as Entity Framework Core, Dapper, or other ORMs.
/// Configure your DbContexts, repository interfaces, and their implementations here.
/// </summary>
public static class DataAccessExtensions
{
    /// <summary>
    /// Adds data access related services to the specified <see cref="IServiceCollection"/>.
    /// </summary>
    /// <param name="services">The <see cref="IServiceCollection"/> to add the data access services to.</param>
    /// <returns>The <see cref="IServiceCollection"/> so that additional calls can be chained.</returns>
    public static IServiceCollection AddDataAccess(this IServiceCollection services)
    {
        services.AddGremlin();
        services.AddPostgres();

        return services;
    }

    /// <summary>
    /// Registers the Gremlin client and the GraphTraversalSource in the DI container.
    ///
    /// What happens here?
    /// 1. GremlinServer = the connection details (hostname, port, user, password)
    /// 2. GremlinClient = the actual client that communicates with the server
    /// 3. GraphTraversalSource = the "g" object through which all queries run
    /// (if you see g.V().Has(...) in the repositories — the "g" comes from here)
    ///
    /// Both are registered as singletons, i.e. there is only one connection
    /// that is reused for the entire lifetime of the app.
    ///
    /// Comparison with Neo4j:
    /// - Neo4j: IGraphClient → graphClient.Cypher.Match(...)
    /// - Gremlin: GraphTraversalSource → g.V().Has(...)
    /// </summary>
    private static void AddGremlin(this IServiceCollection services)
    {
        services.AddSingleton<IGremlinClient>(provider =>
        {
            var gremlinOptions = provider.GetRequiredService<IOptions<GremlinOptions>>().Value;

            // ArcadeDB expects the username as a simple string (e.g. "root"),
            // NOT in the TinkerPop path format "/{database}/{user}".
            var gremlinServer = new GremlinServer(
                hostname: gremlinOptions.Hostname,
                port: gremlinOptions.Port,
                enableSsl: gremlinOptions.EnableSSL,
                username: gremlinOptions.User,
                password: gremlinOptions.Password);

            // The Gremlin server closes connections that stay idle for a few minutes, and the first
            // request on such a connection fails. Pinging keeps the pooled connections in use.
            return new GremlinClient(
                gremlinServer,
                new GraphBinaryMessageSerializer(),
                webSocketConfiguration: options =>
                {
                    options.KeepAliveInterval = TimeSpan.FromSeconds(30);
                    options.KeepAliveTimeout = TimeSpan.FromSeconds(10);
                });
        });

        // ArcadeDB registers one traversal source per database, named like the database.
        // The TinkerPop default "g" points at ArcadeDB's built-in "graph" database, which the
        // service user has no rights on (ArcadeDB enforces that since 26.x).
        services.AddSingleton<GraphTraversalSource>(provider =>
        {
            var client = provider.GetRequiredService<IGremlinClient>();
            var gremlinOptions = provider.GetRequiredService<IOptions<GremlinOptions>>().Value;
            var traversalSource = string.IsNullOrWhiteSpace(gremlinOptions.Database) ? "g" : gremlinOptions.Database;
            var remote = new DriverRemoteConnection(client, traversalSource);
            return AnonymousTraversalSource.Traversal().With(remote);
        });

        // The bulk writes of the graph state go to ArcadeDB's HTTP API.
        services.AddHttpClient(nameof(ArcadeDbHttp), client => client.Timeout = TimeSpan.FromMinutes(5));
        services.AddSingleton(provider => new ArcadeDbHttp(
            provider.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(ArcadeDbHttp)),
            provider.GetRequiredService<IOptions<GremlinOptions>>().Value));

        // Registered before the Kafka consumers and workers, so it starts first.
        services.AddHttpClient();
        services.AddHostedService<ArcadeDbSchemaInitializer>();
        services.AddHostedService<OrphanedGraphCleaner>();
    }

    private static void AddPostgres(this IServiceCollection services)
    {
        services.AddDbContext<InstanceServiceDbContext>((provider, builder) =>
        {
            var postgresOptions = provider.GetRequiredService<IOptions<PostgresOptions>>().Value;

            // Npgsql 10 tries GSS encryption first; the .NET 10 (Ubuntu) runtime image has no
            // libgssapi_krb5, which logs an error on every connect. Postgres runs without Kerberos.
            builder.UseNpgsql(
                $"Host={postgresOptions.Host};" +
                $"Port={postgresOptions.Port};" +
                $"Database={postgresOptions.Database};" +
                $"Username={postgresOptions.User};" +
                $"Password={postgresOptions.Password};" +
                "GSS Encryption Mode=Disable");
        }, ServiceLifetime.Scoped, ServiceLifetime.Scoped);
    }
}