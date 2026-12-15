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
using System.Text.Json;
using Gremlin.Net.Driver.Exceptions;
using Gremlin.Net.Process.Traversal;
using Gaeco.Instance.Infrastructure.Options;
using Gaeco.Instance.Infrastructure.Schema;
using Gaeco.Instance.Infrastructure.Tests.TestUtils.Collection;
using Gaeco.Instance.Infrastructure.Tests.TestUtils.Fixtures;
using Shouldly;

namespace Gaeco.Instance.Infrastructure.Tests.Schema;

[Collection(nameof(DatabaseTestCollection))]
[Trait("Category", "Integration")]
public class ArcadeDbSchemaTests
{
    private readonly GraphTraversalSource g;
    private readonly GremlinOptions options;

    public ArcadeDbSchemaTests(ArcadeDbDatabaseFixture graphFixture)
    {
        g = graphFixture.TraversalSource;
        options = graphFixture.Options;
    }

    [Fact]
    public async Task When_EnsuredTwice_Then_IndexesExistOnce()
    {
        // Arrange
        using var httpClient = new HttpClient();

        // Act
        await ArcadeDbSchema.EnsureAsync(httpClient, options);

        // Assert
        // schema:types lists the type-wide indexes; schema:indexes adds one per bucket.
        var types = await QueryAsync(httpClient, "SELECT FROM schema:types");
        var instanceType = types.Single(t => t.GetProperty("name").GetString() == "Instance");
        instanceType.GetProperty("indexes").EnumerateArray()
            .Select(i => (i.GetProperty("name").GetString(), i.GetProperty("unique").GetBoolean()))
            .ShouldBe([("Instance[ClassificationId]", false), ("Instance[Id]", true)], ignoreOrder: true);
    }

    [Fact]
    public async Task When_IdExists_Then_SecondVertexRejected()
    {
        // Arrange
        await g.AddV("Instance").Property("Id", "same").Promise(t => t.Iterate());

        // Act
        var act = () => g.AddV("Instance").Property("Id", "same").Promise(t => t.Iterate());

        // Assert
        await Should.ThrowAsync<ResponseException>(act);
        (await g.V().Has("Instance", "Id", "same").Count().Promise(t => t.Next())).ShouldBe(1);
    }

    private async Task<List<JsonElement>> QueryAsync(HttpClient httpClient, string sql)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"http://{options.Hostname}:{options.HttpPort}/api/v1/query/{options.Database}")
        {
            Content = JsonContent.Create(new { language = "sql", command = sql }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{options.User}:{options.Password}")));

        using var response = await httpClient.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("result").EnumerateArray().ToList();
    }
}
