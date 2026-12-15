// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using FastEndpoints.Testing;
using Gaeco.Access.Projection;
using Gaeco.Guideline.Projection;
using Gaeco.Ontology.Projection;
using Gaeco.UseCase.Projection;
using Gaeco.Instance.Api.Services;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Shouldly;
using System.Net;
using System.Text.Json.Nodes;
using Xunit;

namespace Gaeco.Instance.Api.Tests.Endpoints;

/// <summary>
/// The admin endpoints: only a caller whose access token carries the admin role of the configured
/// client (<c>resource_access.core-instance.roles</c>, KEYCLOAK_CLIENT_ID in appsettings.Development.json) gets through.
/// </summary>
[Collection(nameof(EndpointTestCollection))]
public class AdminEndpointTests(InstanceServiceApp app) : TestBase<InstanceServiceApp>
{
    private const string Admin = """{"core-instance":{"roles":["admin"]}}""";
    private const string Wall = "https://example.org/class/Wall";

    public static TheoryData<string, string> AdminEndpoints => new()
    {
        { "GET", "/api/admin/deactivated-classifications" },
        { "DELETE", $"/api/admin/deactivated-classifications/instances?classificationId={Uri.EscapeDataString(Wall)}" },
        { "DELETE", "/api/admin/deactivated-classifications/instances/all" },
    };

    private static readonly string?[] NoAdmin =
    [
        // No client roles at all.
        null,
        // The role of another client.
        """{"access-client":{"roles":["admin"]}}""",
        // Another role of this client.
        """{"core-instance":{"roles":["user"]}}""",
        // Not the shape Keycloak sends.
        """{"core-instance":{"roles":"admin"}}""",
    ];

    protected override ValueTask SetupAsync()
    {
        app.Reset();
        app.Deactivated.PurgeAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new PurgeResult(1, 0));
        return ValueTask.CompletedTask;
    }

    [Theory]
    [MemberData(nameof(AdminEndpoints))]
    public async Task Without_a_token_the_admin_endpoints_are_401(string method, string url)
    {
        using var response = await app.Client.SendAsync(new HttpRequestMessage(new HttpMethod(method), url), Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [MemberData(nameof(AdminEndpoints))]
    public async Task Without_the_admin_role_the_admin_endpoints_are_403_and_do_nothing(string method, string url)
    {
        foreach (var resourceAccess in NoAdmin)
        {
            using var client = app.ClientWith(resourceAccess);
            using var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), url), Cancellation);

            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, resourceAccess ?? "without resource_access");
        }

        app.Deactivated.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task An_admin_lists_the_deactivated_classifications()
    {
        var since = new DateTimeOffset(2026, 11, 3, 12, 0, 0, TimeSpan.Zero);
        app.Deactivated.ListAsync(Arg.Any<CancellationToken>()).Returns([new DeactivatedClassificationSummary(Wall, since, 3)]);

        using var client = app.ClientWith(Admin);
        using var response = await client.GetAsync("/api/admin/deactivated-classifications", Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var listed = JsonNode.Parse(await response.Content.ReadAsStringAsync(Cancellation))!.AsArray().ShouldHaveSingleItem()!;
        listed["classificationId"]!.GetValue<string>().ShouldBe(Wall);
        listed["since"]!.GetValue<DateTimeOffset>().ShouldBe(since);
        listed["instanceCount"]!.GetValue<int>().ShouldBe(3);
    }

    [Fact]
    public async Task An_admin_purges_the_instances_of_one_deactivated_classification()
    {
        app.Deactivated.PurgeAsync(Wall, Arg.Any<CancellationToken>()).Returns(new PurgeResult(1, 3));

        using var client = app.ClientWith(Admin);
        using var response = await client.DeleteAsync(
            $"/api/admin/deactivated-classifications/instances?classificationId={Uri.EscapeDataString(Wall)}", Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(Cancellation)).ShouldBe("""{"classifications":1,"instances":3}""");
        await app.Deactivated.Received(1).PurgeAsync(Wall, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Purging_a_classification_that_is_not_deactivated_is_404()
    {
        app.Deactivated.PurgeAsync(Wall, Arg.Any<CancellationToken>()).Returns((PurgeResult?)null);

        using var client = app.ClientWith(Admin);
        using var response = await client.DeleteAsync(
            $"/api/admin/deactivated-classifications/instances?classificationId={Uri.EscapeDataString(Wall)}", Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Purging_without_a_classification_is_400()
    {
        using var client = app.ClientWith(Admin);
        using var response = await client.DeleteAsync("/api/admin/deactivated-classifications/instances", Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        app.Deactivated.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task An_admin_purges_the_instances_of_every_deactivated_classification()
    {
        app.Deactivated.PurgeAllAsync(Arg.Any<CancellationToken>()).Returns(new PurgeResult(2, 5));

        using var client = app.ClientWith(Admin);
        using var response = await client.DeleteAsync("/api/admin/deactivated-classifications/instances/all", Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(Cancellation)).ShouldBe("""{"classifications":2,"instances":5}""");
    }
}
