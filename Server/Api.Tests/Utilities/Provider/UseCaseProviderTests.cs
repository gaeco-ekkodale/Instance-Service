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
using Gaeco.UseCase.Contracts;
using Gaeco.UseCase.Projection;
using Gaeco.Instance.Api.Tests.TestData;
using Gaeco.Instance.Api.Utilities.Provider;
using Shouldly;
using Xunit;

namespace Gaeco.Instance.Api.Tests.Utilities.Provider;

/// <summary>
/// Runs access and use case events through the real projections and checks the use cases the
/// provider returns for a set of user groups.
/// </summary>
public sealed class UseCaseProviderTests : IAsyncLifetime
{
    private static readonly Guid Planners = Guid.Parse("0b7e0000-0000-0000-0000-00000000000a");
    private static readonly Guid Viewers = Guid.Parse("0b7e0000-0000-0000-0000-00000000000d");
    private static readonly Guid Others = Guid.Parse("0b7e0000-0000-0000-0000-00000000000e");

    private static readonly Guid FireProtection = Guid.Parse("6f1c0000-0000-0000-0000-000000000001");
    private static readonly Guid Acoustics = Guid.Parse("6f1c0000-0000-0000-0000-000000000002");
    private static readonly Guid Energy = Guid.Parse("6f1c0000-0000-0000-0000-000000000003");

    private const string Building = "https://example.org/class/Building";
    private const string Height = "https://example.org/property/Height";

    private AccessProjectionDatabase _database = null!;

    public async ValueTask InitializeAsync()
    {
        _database = await AccessProjectionDatabase.CreateAsync();
        await _database.ApplyAsync(
            new UseCaseUpserted { UseCaseId = FireProtection, Name = "Fire protection", Description = "Fire ratings" },
            new UseCaseUpserted { UseCaseId = Acoustics, Name = "Acoustics" },
            new UseCaseUpserted { UseCaseId = Energy, Name = "Energy" },
            Right(FireProtection, Planners, AccessRights.Write),
            Right(Acoustics, Viewers, AccessRights.Read),
            Right(Energy, Others, AccessRights.Read));
    }

    public ValueTask DisposeAsync() => _database.DisposeAsync();

    private static ClassificationRightsUpserted Right(Guid useCase, Guid group, string right) => new()
    {
        UseCaseId = useCase,
        UserGroupId = group,
        ClassificationIdentifier = Building,
        Properties = [new PropertyRightContent { PropertyIdentifier = Height, Right = right }]
    };

    private Task<IReadOnlyList<UseCaseInfo>> ReadAsync(params string[] userGroupIds) =>
        _database.ReadAsync<IUseCaseProvider, IReadOnlyList<UseCaseInfo>>(p => p.GetUseCasesAsync(userGroupIds));

    [Fact]
    public async Task Returns_the_use_cases_in_which_the_groups_have_a_right_ordered_by_name()
    {
        var useCases = await ReadAsync(Planners.ToString(), Viewers.ToString());

        useCases.ShouldBe(
        [
            new UseCaseInfo(Acoustics, "Acoustics", null),
            new UseCaseInfo(FireProtection, "Fire protection", "Fire ratings")
        ]);
    }

    [Fact]
    public async Task Groups_without_rights_and_ids_that_are_no_guid_get_nothing()
    {
        (await ReadAsync(Guid.NewGuid().ToString())).ShouldBeEmpty();
        (await ReadAsync("not-a-guid")).ShouldBeEmpty();
        (await ReadAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_use_case_the_use_case_projection_does_not_know_is_left_out()
    {
        await _database.ApplyAsync(new UseCaseDeleted { UseCaseId = Acoustics });

        (await ReadAsync(Viewers.ToString())).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_renamed_use_case_is_returned_with_its_new_name()
    {
        await _database.ApplyAsync(new UseCaseUpserted { UseCaseId = Acoustics, Name = "Sound insulation" });

        (await ReadAsync(Viewers.ToString())).ShouldBe([new UseCaseInfo(Acoustics, "Sound insulation", null)]);
    }
}
