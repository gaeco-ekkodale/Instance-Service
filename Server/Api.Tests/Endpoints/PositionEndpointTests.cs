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
using Gaeco.Instance.Api.Hubs;
using Gaeco.Instance.Api.Tests.TestData;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Enums;
using Gaeco.Instance.Domain.Repositories;
using NSubstitute;
using Shouldly;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Xunit;

namespace Gaeco.Instance.Api.Tests.Endpoints;

/// <summary>
/// Reading and saving where the nodes lie on a board: who may do which, the shape on the wire, and
/// the announcement of a save on the graph hub.
/// </summary>
[Collection(nameof(EndpointTestCollection))]
public class PositionEndpointTests(InstanceServiceApp app) : TestBase<InstanceServiceApp>
{
    private const string UseCaseId = "3fa85f64-5717-4562-b3fc-2c963f66afa6";
    private static readonly Guid UseCase = Guid.Parse(UseCaseId);
    private const string Group = "0e2c1f0a-7d4b-4a59-9a6e-5b8f3c2d1e00";
    private const string Url = $"/{UseCaseId}/Instances/graph/positions/hierarchy";

    protected override ValueTask SetupAsync()
    {
        app.Reset();
        app.UserGroups.GetUserGroupIdsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns([Group]);
        return ValueTask.CompletedTask;
    }

    private void GrantOnly(params PropertyRight[] rights) =>
        app.AccessRights.ReturnsRights(rights.Select((right, at) => new AccessRight
        {
            UseCaseId = UseCase,
            UserGroupId = Guid.Parse(Group),
            ClassificationIdentifier = $"https://example.org/class/{at}",
            Right = right
        }));

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private static string Save(string placement, params (string Id, float X, float Y)[] nodes) =>
        $$"""
        {"placement":"{{placement}}","ids":[{{string.Join(",", nodes.Select(n => $"\"{n.Id}\""))}}],
         "x":[{{string.Join(",", nodes.Select(n => n.X.ToString(System.Globalization.CultureInfo.InvariantCulture)))}}],
         "y":[{{string.Join(",", nodes.Select(n => n.Y.ToString(System.Globalization.CultureInfo.InvariantCulture)))}}],
         "sender":"tab-1"}
        """;

    [Fact]
    public async Task Positions_RequireAToken()
    {
        using var read = await app.Client.GetAsync(Url, Cancellation);
        using var save = await app.Client.PutAsync(Url, Json(Save("Move", ("n1", 1, 2))), Cancellation);

        read.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        save.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    /// <summary>A token of the realm issued for another client (here the homepage's) is no token for this service.</summary>
    [Fact]
    public async Task Positions_RequireATokenForTheService()
    {
        GrantOnly(PropertyRight.Read);
        using var client = app.CreateClient(c =>
            c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", InstanceServiceApp.Token(audience: "core-homepage")));

        using var read = await client.GetAsync(Url, Cancellation);

        read.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Read_WithoutARightInTheUseCase_IsForbidden()
    {
        GrantOnly();

        using var response = await app.AuthenticatedClient.GetAsync(Url, Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        await app.Positions.DidNotReceiveWithAnyArgs().Read(default!, default!, default, default);
    }

    [Fact]
    public async Task Read_ByAReader_GivesTheColumnsTheSequenceAndNoWriting()
    {
        GrantOnly(PropertyRight.Read);
        app.Positions.Read(UseCase, "hierarchy", 7, Arg.Any<CancellationToken>())
            .Returns(new BoardPlaces(9, [new PlacedNode("n1", 1.5f, -2f, true), new PlacedNode("n2", 3f, 4f)]));

        using var response = await app.AuthenticatedClient.GetAsync($"{Url}?since=7", Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(Cancellation))!;
        json.ToJsonString().ShouldBe("""{"sequence":9,"canWrite":false,"ids":["n1","n2"],"x":[1.5,3],"y":[-2,4],"byHand":[0]}""");
    }

    [Fact]
    public async Task Read_ByAWriterOfAnyClassification_MayWrite()
    {
        GrantOnly(PropertyRight.Read, PropertyRight.Write);
        app.Positions.Read(UseCase, "class", 0, Arg.Any<CancellationToken>()).Returns(new BoardPlaces(0, []));

        using var response = await app.AuthenticatedClient.GetAsync($"/{UseCaseId}/Instances/graph/positions/class", Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        JsonNode.Parse(await response.Content.ReadAsStringAsync(Cancellation))!["canWrite"]!.GetValue<bool>().ShouldBeTrue();
    }

    [Fact]
    public async Task Save_ByAReader_IsForbiddenAndWritesNothing()
    {
        GrantOnly(PropertyRight.Read);

        using var response = await app.AuthenticatedClient.PutAsync(Url, Json(Save("Move", ("n1", 1, 2))), Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        await app.Positions.DidNotReceiveWithAnyArgs().Write(default!, default!, default!, default, default!, default);
        app.PositionNotifier.Reader.TryRead(out _).ShouldBeFalse();
    }

    [Fact]
    public async Task Save_ByAWriter_WritesAsTheUserAndAnnouncesThePlaces()
    {
        GrantOnly(PropertyRight.Write);
        app.Positions.Write(UseCase, "hierarchy", Arg.Any<IReadOnlyCollection<PlacedNode>>(), Placement.Move, "user-1", Arg.Any<CancellationToken>())
            .Returns(call => new WrittenPlaces(12, [.. call.ArgAt<IReadOnlyCollection<PlacedNode>>(2).Select(n => n with { ByHand = true })]));

        using var response = await app.AuthenticatedClient.PutAsync(Url, Json(Save("Move", ("n1", 1, 2), ("n2", -3.25f, 4))), Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(Cancellation)).ShouldBe("""{"sequence":12,"written":2}""");
        await app.Positions.Received(1).Write(UseCase, "hierarchy",
            Arg.Is<IReadOnlyCollection<PlacedNode>>(nodes => nodes.SequenceEqual(new[] { new PlacedNode("n1", 1, 2, false), new PlacedNode("n2", -3.25f, 4, false) })),
            Placement.Move, "user-1", Arg.Any<CancellationToken>());

        app.PositionNotifier.Reader.TryRead(out var announced).ShouldBeTrue();
        announced!.UseCaseId.ShouldBe(UseCase);
        var change = announced.Change;
        (change.Board, change.Sequence, change.Placement, change.Sender).ShouldBe(("hierarchy", 12L, "Move", "tab-1"));
        change.Nodes!.Ids.ShouldBe(["n1", "n2"]);
        change.Nodes.X.ShouldBe([1f, -3.25f]);
        change.Nodes.Y.ShouldBe([2f, 4f]);
        change.Nodes.ByHand.ShouldBe([0, 1]);
    }

    [Fact]
    public async Task Save_OfMoreThanAnAnnouncementCarries_AnnouncesOnlyTheSequence()
    {
        GrantOnly(PropertyRight.Write);
        var nodes = Enumerable.Range(0, GraphHub.MaxAnnouncedIds + 1).Select(i => ($"n{i}", (float)i, 0f)).ToArray();
        app.Positions.Write(UseCase, "hierarchy", Arg.Any<IReadOnlyCollection<PlacedNode>>(), Placement.Arrange, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => new WrittenPlaces(3, [.. call.ArgAt<IReadOnlyCollection<PlacedNode>>(2)]));

        using var response = await app.AuthenticatedClient.PutAsync(Url, Json(Save("Arrange", nodes)), Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        app.PositionNotifier.Reader.TryRead(out var announced).ShouldBeTrue();
        (announced!.Change.Sequence, announced.Change.Placement, announced.Change.Nodes).ShouldBe((3L, "Arrange", null));
    }

    [Fact]
    public async Task Save_ThatChangesNothing_HasNoSequenceAndIsNotAnnounced()
    {
        GrantOnly(PropertyRight.Write);
        app.Positions.Write(default!, default!, default!, default, default!, default).ReturnsForAnyArgs((WrittenPlaces?)null);

        using var response = await app.AuthenticatedClient.PutAsync(Url, Json(Save("Place", ("n1", 1, 2))), Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(Cancellation)).ShouldBe("""{"sequence":null,"written":0}""");
        app.PositionNotifier.Reader.TryRead(out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData(Url, """{"placement":"Move","ids":["n1","n2"],"x":[1],"y":[2,3]}""")]
    [InlineData(Url, """{"placement":"Move","ids":[],"x":[],"y":[]}""")]
    [InlineData(Url, """{"placement":"Move","ids":[""],"x":[1],"y":[2]}""")]
    [InlineData(Url, """{"placement":"Sideways","ids":["n1"],"x":[1],"y":[2]}""")]
    [InlineData($"/{UseCaseId}/Instances/graph/positions/Not%20a%20board", """{"placement":"Move","ids":["n1"],"x":[1],"y":[2]}""")]
    public async Task Save_Malformed_IsABadRequest(string url, string body)
    {
        GrantOnly(PropertyRight.Write);

        using var response = await app.AuthenticatedClient.PutAsync(url, Json(body), Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        await app.Positions.DidNotReceiveWithAnyArgs().Write(default!, default!, default!, default, default!, default);
    }
}
