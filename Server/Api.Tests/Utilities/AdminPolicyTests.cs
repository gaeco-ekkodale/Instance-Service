// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Api.Authorization;
using Shouldly;
using System.Security.Claims;
using Xunit;

namespace Gaeco.Instance.Api.Tests.Utilities;

/// <summary>
/// An admin is whoever has the admin role of the configured client in <c>resource_access</c>, as
/// the clients decide it; anything else in the token does not count.
/// </summary>
public class AdminPolicyTests
{
    private const string Client = "instance-client";
    private const string Role = "admin";

    private static ClaimsPrincipal User(params Claim[] claims) => new(new ClaimsIdentity(claims, "Bearer"));

    private static Claim ResourceAccess(string json) => new(AdminPolicy.ResourceAccessClaim, json, "JSON");

    [Fact]
    public void The_admin_role_of_the_client_makes_an_admin() =>
        AdminPolicy.IsAdmin(User(ResourceAccess("""{"account":{"roles":["view-profile"]},"instance-client":{"roles":["user","admin"]}}""")), Client, Role)
            .ShouldBeTrue();

    [Theory]
    [InlineData("""{"access-client":{"roles":["admin"]}}""")]
    [InlineData("""{"instance-client":{"roles":["Admin"]}}""")]
    [InlineData("""{"instance-client":{"roles":"admin"}}""")]
    [InlineData("""{"instance-client":["admin"]}""")]
    [InlineData("""["admin"]""")]
    [InlineData("not json")]
    public void Anything_else_in_resource_access_makes_no_admin(string resourceAccess) =>
        AdminPolicy.IsAdmin(User(ResourceAccess(resourceAccess)), Client, Role).ShouldBeFalse();

    [Fact]
    public void A_realm_role_or_a_role_claim_makes_no_admin() =>
        AdminPolicy.IsAdmin(
            User(
                new Claim("realm_access", """{"roles":["admin"]}""", "JSON"),
                new Claim(ClaimTypes.Role, Role)),
            Client, Role).ShouldBeFalse();
}
