// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Infrastructure.Options;
using Gaeco.Instance.Infrastructure.Schema;
using Microsoft.Extensions.Options;

namespace Gaeco.Instance.Api.Services;

/// <summary>
/// Creates the ArcadeDB types and indexes (<see cref="ArcadeDbSchema"/>) at startup.
/// </summary>
/// <remarks>
/// The host awaits <see cref="StartAsync"/> before it starts the hosted services registered after
/// it and before it accepts requests, so no traversal runs before the indexes exist.
/// </remarks>
public class ArcadeDbSchemaInitializer : IHostedService
{
    private const int MaxAttempts = 30;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly GremlinOptions _options;
    private readonly ILogger<ArcadeDbSchemaInitializer> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="ArcadeDbSchemaInitializer"/> class.
    /// </summary>
    /// <param name="httpClientFactory">Creates the client for ArcadeDB's HTTP API.</param>
    /// <param name="options">The ArcadeDB connection settings.</param>
    /// <param name="logger">The logger.</param>
    public ArcadeDbSchemaInitializer(
        IHttpClientFactory httpClientFactory,
        IOptions<GremlinOptions> options,
        ILogger<ArcadeDbSchemaInitializer> logger)
    {
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _logger = logger;
    }

    /// <summary>
    /// Runs the schema statements, retrying while ArcadeDB is not reachable yet.
    /// </summary>
    /// <param name="cancellationToken">Signalled when startup is aborted.</param>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_options.Database))
        {
            _logger.LogWarning("No ArcadeDB database configured, the instance indexes are not created");
            return;
        }

        using var httpClient = _httpClientFactory.CreateClient(nameof(ArcadeDbSchemaInitializer));

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await ArcadeDbSchema.EnsureAsync(httpClient, _options, cancellationToken);
                _logger.LogInformation("ArcadeDB schema of database {Database} is up to date", _options.Database);
                return;
            }
            catch (HttpRequestException ex) when (attempt < MaxAttempts)
            {
                _logger.LogWarning(ex,
                    "ArcadeDB not reachable at {Host}:{Port} (attempt {Attempt}/{MaxAttempts}), retrying",
                    _options.Hostname, _options.HttpPort, attempt, MaxAttempts);
                await Task.Delay(RetryDelay, cancellationToken);
            }
        }
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
