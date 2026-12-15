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
using Gaeco.Instance.Api.Tests.TestData;
using Gaeco.Instance.Api.Utilities.Provider;
using Gaeco.Instance.Domain.Models.Enums;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Xunit;

namespace Gaeco.Instance.Api.Tests.Utilities.Provider;

/// <summary>
/// Runs user group events through the real projection and checks the groups the provider resolves
/// from the <c>groups</c> claim of a token.
/// </summary>
public sealed class UserGroupProviderTests : IAsyncLifetime
{
    private static readonly Guid Planners = Guid.Parse("0b7e0000-0000-0000-0000-00000000000a");
    private static readonly Guid Site = Guid.Parse("0b7e0000-0000-0000-0000-00000000000b");
    private static readonly Guid PlannersSite = Guid.Parse("0b7e0000-0000-0000-0000-00000000000c");
    private static readonly Guid Viewers = Guid.Parse("0b7e0000-0000-0000-0000-00000000000d");

    private AccessProjectionDatabase _database = null!;

    public async ValueTask InitializeAsync()
    {
        _database = await AccessProjectionDatabase.CreateAsync();
        await _database.ApplyAsync(
            Group(Planners, "Planners", "/Planners"),
            Group(Site, "Site", "/Site"),
            Group(PlannersSite, "Site", "/Planners/Site"),
            Group(Viewers, "Viewers", "/Viewers"));
    }

    public ValueTask DisposeAsync() => _database.DisposeAsync();

    private static UserGroupUpserted Group(Guid id, string name, string path) => new() { UserGroupId = id, Name = name, Path = path };

    // Unsigned: the provider reads the claims of a token the authentication has already validated.
    private static string Token(params string[] groups) =>
        new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            claims: [new Claim("sub", "user-1"), .. groups.Select(g => new Claim("groups", g))]));

    private Task<List<string>> ResolveAsync(string token) =>
        _database.ReadAsync<IUserGroupProvider, List<string>>(p => p.GetUserGroupIdsAsync(token));

    [Fact]
    public async Task A_group_path_resolves_to_the_keycloak_id_of_the_group()
    {
        var groupIds = await ResolveAsync(Token("/Planners"));

        // The id in the format Keycloak uses, as the rights carry it.
        groupIds.ShouldBe(["0b7e0000-0000-0000-0000-00000000000a"]);
    }

    [Fact]
    public async Task Every_group_of_the_claim_is_resolved()
    {
        var groupIds = await ResolveAsync(Token("/Viewers", "/Planners"));

        groupIds.Order().ShouldBe(new[] { Planners.ToString(), Viewers.ToString() }.Order());
    }

    [Fact]
    public async Task A_path_matches_exactly_and_a_name_only_a_top_level_group()
    {
        (await ResolveAsync(Token("/Planners/Site"))).ShouldBe([PlannersSite.ToString()]);
        (await ResolveAsync(Token("Site"))).ShouldBe([Site.ToString()]);
    }

    [Fact]
    public async Task Unknown_groups_and_a_token_without_groups_resolve_to_nothing()
    {
        (await ResolveAsync(Token("/Unknown", "/Viewers"))).ShouldBe([Viewers.ToString()]);
        (await ResolveAsync(Token("/planners"))).ShouldBeEmpty();
        (await ResolveAsync(Token())).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_moved_or_deleted_group_follows_its_events()
    {
        await _database.ApplyAsync(
            Group(Viewers, "Readers", "/Readers"),
            new UserGroupDeleted { UserGroupId = Planners });

        (await ResolveAsync(Token("/Viewers"))).ShouldBeEmpty();
        (await ResolveAsync(Token("/Readers"))).ShouldBe([Viewers.ToString()]);
        (await ResolveAsync(Token("/Planners"))).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_resolved_groups_read_their_rights()
    {
        var useCase = Guid.Parse("6f1c0000-0000-0000-0000-000000000001");
        const string building = "https://example.org/class/Building";
        const string height = "https://example.org/property/Height";
        await _database.ApplyAsync(
            new ClassificationRightsUpserted
            {
                UseCaseId = useCase,
                UserGroupId = Planners,
                ClassificationIdentifier = building,
                Properties = [new PropertyRightContent { PropertyIdentifier = height, Right = AccessRights.Write }]
            });

        var groupIds = await ResolveAsync(Token("/Planners"));
        var rights = await _database.ReadAsync(p => p.GetAccessRightsAsync(useCase, groupIds));

        rights.Select(r => (r.UserGroupId, r.ClassificationIdentifier, r.PropertyIdentifier, r.Right))
            .ShouldBe([(Planners, building, height, PropertyRight.Write)]);
    }

    [Fact]
    public async Task A_request_resolves_its_groups_once()
    {
        var ct = TestContext.Current.CancellationToken;
        var token = Token("/Planners", "/Late");

        await using var scope = _database.Services.CreateAsyncScope();
        var provider = scope.ServiceProvider.GetRequiredService<IUserGroupProvider>();
        var first = await provider.GetUserGroupIdsAsync(token, ct);
        first.Add("changed by a caller");

        await _database.ApplyAsync(Group(Guid.Parse("0b7e0000-0000-0000-0000-00000000000e"), "Late", "/Late"));

        // Each caller gets its own copy; the next request sees the new group.
        (await provider.GetUserGroupIdsAsync(token, ct)).ShouldBe([Planners.ToString()]);
        (await ResolveAsync(token)).Count.ShouldBe(2);
    }
}
