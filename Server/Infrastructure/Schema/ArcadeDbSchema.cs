// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Gaeco.Instance.Infrastructure.Options;

namespace Gaeco.Instance.Infrastructure.Schema;

/// <summary>
/// Creates the ArcadeDB schema the Gremlin traversals rely on.
/// </summary>
/// <remarks>
/// <c>AddV("Instance")</c> creates the vertex type on the fly, but without properties or indexes,
/// so every <c>Has("Instance", "Id", id)</c> scans all instances. ArcadeDB's Gremlin uses an index
/// for equality only; <c>P.Within(...)</c> still scans.
/// Gremlin has no DDL, so the statements go to ArcadeDB's HTTP command endpoint. All of them are
/// idempotent. The unique index fails to build if two vertices share an <c>Id</c>.
/// </remarks>
public static class ArcadeDbSchema
{
    /// <summary>The SQL statements, in execution order.</summary>
    public static readonly IReadOnlyList<string> Statements =
    [
        "CREATE VERTEX TYPE Instance IF NOT EXISTS",
        "CREATE PROPERTY Instance.Id IF NOT EXISTS STRING",
        "CREATE PROPERTY Instance.ClassificationId IF NOT EXISTS STRING",
        "CREATE INDEX IF NOT EXISTS ON Instance (Id) UNIQUE",
        "CREATE INDEX IF NOT EXISTS ON Instance (ClassificationId) NOTUNIQUE",
    ];

    /// <summary>
    /// Runs <see cref="Statements"/> against the database named in <paramref name="options"/>.
    /// </summary>
    /// <param name="httpClient">Client used for the HTTP API.</param>
    /// <param name="options">Connection settings; <see cref="GremlinOptions.Database"/> must be set.</param>
    /// <param name="cancellationToken">Cancels the remaining statements.</param>
    /// <exception cref="InvalidOperationException">ArcadeDB rejected a statement.</exception>
    public static async Task EnsureAsync(HttpClient httpClient, GremlinOptions options, CancellationToken cancellationToken = default)
    {
        var scheme = options.EnableSSL ? "https" : "http";
        var uri = new Uri($"{scheme}://{options.Hostname}:{options.HttpPort}/api/v1/command/{Uri.EscapeDataString(options.Database)}");
        var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{options.User}:{options.Password}"));

        foreach (var statement in Statements)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, uri)
            {
                Content = JsonContent.Create(new { language = "sql", command = statement }),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);

            using var response = await httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                throw new InvalidOperationException(
                    $"ArcadeDB rejected '{statement}' with {(int)response.StatusCode}: {body}");
            }
        }
    }
}
