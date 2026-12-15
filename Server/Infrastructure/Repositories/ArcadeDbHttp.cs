// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Gaeco.Instance.Infrastructure.Exceptions;
using Gaeco.Instance.Infrastructure.Options;

namespace Gaeco.Instance.Infrastructure.Repositories;

/// <summary>
/// ArcadeDB's HTTP API, for the bulk writes of the graph state: SQL commands and scripts.
/// </summary>
/// <remarks>
/// A script with <c>BEGIN … COMMIT</c> is one transaction. The batch endpoint
/// (<c>/api/v1/batch</c>) is not used: it bypasses the transactions, writes without a WAL by default
/// and fails on concurrent use.
/// </remarks>
public sealed class ArcadeDbHttp
{
    private readonly HttpClient _http;
    private readonly Uri _command;
    private readonly AuthenticationHeaderValue _authorization;

    /// <summary>A client over <paramref name="http"/> for the database in <paramref name="options"/>.</summary>
    public ArcadeDbHttp(HttpClient http, GremlinOptions options)
    {
        _http = http;
        var scheme = options.EnableSSL ? "https" : "http";
        var database = Uri.EscapeDataString(options.Database);
        _command = new Uri($"{scheme}://{options.Hostname}:{options.HttpPort}/api/v1/command/{database}");
        _authorization = new AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{options.User}:{options.Password}")));
    }

    /// <summary>Runs a SQL statement and returns the <c>result</c> array, without the default limit of 20,000 rows.</summary>
    /// <exception cref="ArcadeDbException">ArcadeDB refused the statement.</exception>
    public Task<JsonElement> Sql(string command, object? parameters = null, CancellationToken ct = default) =>
        Command("sql", command, parameters, ct);

    /// <summary>Runs a SQL script, e.g. a transaction with <c>FOREACH</c>, and returns the <c>result</c> array.</summary>
    /// <exception cref="ArcadeDbException">ArcadeDB refused the script.</exception>
    public Task<JsonElement> Script(string script, object? parameters = null, CancellationToken ct = default) =>
        Command("sqlscript", script, parameters, ct);

    private async Task<JsonElement> Command(string language, string command, object? parameters, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, _command)
        {
            Content = JsonContent.Create(new { language, command, @params = parameters, limit = -1 }),
        };
        request.Headers.Authorization = _authorization;

        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            throw new ArcadeDbException(response.StatusCode, body[..Math.Min(body.Length, 2000)]);
        }

        // Parsed from the stream into pooled buffers: the edges of a flush can be megabytes of JSON,
        // which as a string would take twice that.
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        return document.RootElement.TryGetProperty("result", out var result) ? result.Clone() : default;
    }
}

/// <summary>ArcadeDB refused a command sent over HTTP.</summary>
/// <param name="statusCode">The HTTP status of the answer; 409 for a duplicate key.</param>
/// <param name="body">The start of the answer.</param>
public sealed class ArcadeDbException(HttpStatusCode statusCode, string body)
    : DatabaseException($"ArcadeDB answered {(int)statusCode}: {body}")
{
    /// <summary>The HTTP status of the answer.</summary>
    public HttpStatusCode StatusCode { get; } = statusCode;

    /// <summary>Whether a unique index refused a key that is there already.</summary>
    public bool IsDuplicateKey => Message.Contains("DuplicatedKeyException", StringComparison.Ordinal);
}
