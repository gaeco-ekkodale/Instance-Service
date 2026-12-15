// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Gaeco.Instance.Api.Services;
using Gaeco.Instance.Infrastructure;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Shouldly;

namespace Gaeco.Instance.Api.Tests.Services;

/// <summary>
/// An element is locked for its editor for a while after each change; other users of the client
/// see the lock and may not change the element until it is released or has run out.
/// </summary>
public class InstanceLockServiceTests
{
    private static readonly Guid UseCase = Guid.Parse("0e5ac0de-0000-4000-8000-000000000001");
    private static readonly string Anna = TokenFor("anna", "Anna");
    private static readonly string Ben = TokenFor("ben", "Ben");

    private readonly FakeClock _clock = new(new DateTimeOffset(2026, 11, 11, 9, 0, 0, TimeSpan.Zero));
    private readonly InstanceServiceDbContext _context = new(new DbContextOptionsBuilder<InstanceServiceDbContext>()
        .UseInMemoryDatabase($"locks-{Guid.NewGuid()}").Options);

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_first_change_locks_the_element_for_its_editor()
    {
        var state = (await Service().AcquireAsync(UseCase, ["room"], Anna, Ct)).ShouldHaveSingleItem();

        (state.IsOwn, state.UserName, state.ExpiresAt).ShouldBe((true, "Anna", _clock.Now.AddMinutes(15)));
    }

    [Fact]
    public async Task Each_further_change_restarts_the_time()
    {
        await Service().AcquireAsync(UseCase, ["room"], Anna, Ct);
        _clock.Now = _clock.Now.AddMinutes(10);

        var state = (await Service().AcquireAsync(UseCase, ["room"], Anna, Ct)).Single();

        state.ExpiresAt.ShouldBe(_clock.Now.AddMinutes(15));
    }

    [Fact]
    public async Task Others_see_the_lock_and_cannot_take_it()
    {
        await Service().AcquireAsync(UseCase, ["room"], Anna, Ct);

        var state = (await Service().AcquireAsync(UseCase, ["room", "door"], Ben, Ct)).ToDictionary(s => s.InstanceId);

        (state["room"].IsOwn, state["room"].UserName).ShouldBe((false, "Anna"));
        state["door"].IsOwn.ShouldBeTrue();
        await Should.ThrowAsync<InstanceLockedException>(() => Service().EnsureNotLockedByOthersAsync(["room"], Ben, Ct));
        await Service().EnsureNotLockedByOthersAsync(["room"], Anna, Ct);
    }

    [Fact]
    public async Task An_expired_lock_no_longer_holds_others_back()
    {
        await Service().AcquireAsync(UseCase, ["room"], Anna, Ct);
        _clock.Now = _clock.Now.AddMinutes(16);

        (await Service().GetAsync(["room"], Ben, Ct)).ShouldBeEmpty();
        await Service().EnsureNotLockedByOthersAsync(["room"], Ben, Ct);
        (await Service().AcquireAsync(UseCase, ["room"], Ben, Ct)).Single().IsOwn.ShouldBeTrue();
    }

    [Fact]
    public async Task Releasing_frees_the_callers_own_locks_and_force_those_of_others()
    {
        await Service().AcquireAsync(UseCase, ["room"], Anna, Ct);
        await Service().AcquireAsync(UseCase, ["door"], Ben, Ct);

        await Service().ReleaseAsync(["room", "door"], force: false, Ben, Ct);
        (await Service().GetAsync(["room", "door"], Ben, Ct)).Select(s => s.InstanceId).ShouldBe(["room"]);

        await Service().ReleaseAsync(["room"], force: true, Ben, Ct);
        (await Service().GetAsync(["room"], Ben, Ct)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Updates_and_deletes_of_a_locked_element_are_refused_before_they_reach_the_service()
    {
        await Service().AcquireAsync(UseCase, ["room"], Anna, Ct);
        var inner = Substitute.For<IInstanceManagementService>();
        var service = new LockingInstanceManagementService(inner, Service());
        var update = new UpdateInstanceCommand { Instance = new() { Id = "room" } };
        var room = new InstanceMetadataResult { Metadata = new() { Id = "room" } };

        await Should.ThrowAsync<InstanceLockedException>(() => service.UpdateAsync(UseCase, update, Ben, Ct));
        await Should.ThrowAsync<InstanceLockedException>(() => service.DeleteAsync(UseCase, room, Ben, Ct));
        await service.UpdateAsync(UseCase, update, Anna, Ct);

        await inner.Received(1).UpdateAsync(UseCase, update, Anna, Ct);
        await inner.DidNotReceiveWithAnyArgs().DeleteAsync(default, default!, default!, default);
    }

    private InstanceLockService Service() => new(_context, Microsoft.Extensions.Options.Options.Create(new InstanceLockOptions()), _clock);

    /// <summary>An unsigned token; the service reads the claims of tokens the middleware validated.</summary>
    private static string TokenFor(string subject, string name) =>
        new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(claims: [new Claim("sub", subject), new Claim("name", name)]));

    private sealed class FakeClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
