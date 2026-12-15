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
using Gaeco.Instance.Api.Utilities;
using Gaeco.Instance.Api.Utilities.Provider;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Enums;
using Gaeco.Instance.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace Gaeco.Instance.Api.Tests.Utilities.Provider;

/// <summary>
/// Runs access events through the real projection and checks the rights the provider reads from it.
/// </summary>
public sealed class AccessRightsProviderTests : IAsyncLifetime
{
    private const string Building = "https://example.org/class/Building";
    private const string Floor = "https://example.org/class/Floor";
    private const string Height = "https://example.org/property/Height";
    private const string Name = "https://example.org/property/Name";

    private static readonly Guid UseCase = Guid.Parse("6f1c0000-0000-0000-0000-000000000001");
    private static readonly Guid OtherUseCase = Guid.Parse("6f1c0000-0000-0000-0000-000000000002");
    private static readonly Guid Editors = Guid.Parse("0b7e0000-0000-0000-0000-000000000001");
    private static readonly Guid Viewers = Guid.Parse("0b7e0000-0000-0000-0000-000000000002");

    private AccessProjectionDatabase _database = null!;

    public async ValueTask InitializeAsync() => _database = await AccessProjectionDatabase.CreateAsync();

    public ValueTask DisposeAsync() => _database.DisposeAsync();

    private static ClassificationRightsUpserted Rights(Guid useCase, Guid group, string classification, params (string Property, string Right)[] properties) => new()
    {
        UseCaseId = useCase,
        UserGroupId = group,
        ClassificationIdentifier = classification,
        Properties = properties.Select(p => new PropertyRightContent { PropertyIdentifier = p.Property, Right = p.Right }).ToList()
    };

    private static (Guid Group, string Classification, string Property, PropertyRight Right)[] Rows(IEnumerable<AccessRight> rights) =>
        rights.Select(r => (r.UserGroupId, r.ClassificationIdentifier, r.PropertyIdentifier, r.Right)).Order().ToArray();

    [Fact]
    public async Task Rights_of_the_callers_groups_in_the_use_case_stay_per_group()
    {
        await _database.ApplyAsync(
            Rights(UseCase, Editors, Building, (Height, AccessRights.Write), (Name, AccessRights.Read)),
            Rights(UseCase, Viewers, Building, (Height, AccessRights.Read)),
            Rights(OtherUseCase, Editors, Floor, (Height, AccessRights.Write)));

        var rights = await _database.ReadAsync(p => p.GetAccessRightsAsync(UseCase, [Editors.ToString(), Viewers.ToString()]));

        Rows(rights).ShouldBe(new[]
        {
            (Editors, Building, Height, PropertyRight.Write),
            (Editors, Building, Name, PropertyRight.Read),
            (Viewers, Building, Height, PropertyRight.Read)
        }.Order().ToArray());
        rights.ShouldAllBe(r => r.UseCaseId == UseCase);
    }

    [Fact]
    public async Task Groups_the_caller_is_not_in_are_left_out()
    {
        await _database.ApplyAsync(
            Rights(UseCase, Editors, Building, (Height, AccessRights.Write)),
            Rights(UseCase, Viewers, Building, (Height, AccessRights.Read)));

        var rights = await _database.ReadAsync(p => p.GetAccessRightsAsync(UseCase, [Viewers.ToString(), "/not-a-guid"]));

        Rows(rights).ShouldBe([(Viewers, Building, Height, PropertyRight.Read)]);
    }

    [Fact]
    public async Task No_groups_or_an_unknown_use_case_read_nothing()
    {
        await _database.ApplyAsync(Rights(UseCase, Editors, Building, (Height, AccessRights.Write)));

        (await _database.ReadAsync(p => p.GetAccessRightsAsync(UseCase, []))).ShouldBeEmpty();
        (await _database.ReadAsync(p => p.GetAccessRightsAsync(Guid.Empty, [Editors.ToString()]))).ShouldBeEmpty();
        (await _database.ReadAsync(p => p.GetAccessRightsAsync(OtherUseCase, [Editors.ToString()]))).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_deleted_or_replaced_right_is_gone()
    {
        await _database.ApplyAsync(
            Rights(UseCase, Editors, Building, (Height, AccessRights.Write), (Name, AccessRights.Write)),
            Rights(UseCase, Editors, Floor, (Height, AccessRights.Write)),
            Rights(UseCase, Editors, Building, (Name, AccessRights.Read)),
            new ClassificationRightsDeleted { UseCaseId = UseCase, UserGroupId = Editors, ClassificationIdentifier = Floor });

        var rights = await _database.ReadAsync(p => p.GetAccessRightsAsync(UseCase, [Editors.ToString()]));

        Rows(rights).ShouldBe([(Editors, Building, Name, PropertyRight.Read)]);
    }

    [Fact]
    public async Task Rights_on_a_deactivated_classification_are_left_out()
    {
        await _database.ApplyAsync(
            Rights(UseCase, Editors, Building, (Height, AccessRights.Write)),
            Rights(UseCase, Editors, Floor, (Height, AccessRights.Read)));
        await _database.ReadAsync<InstanceServiceDbContext, int>(db =>
        {
            db.DeactivatedClassifications.Add(new DeactivatedClassification { Identifier = Floor });
            return db.SaveChangesAsync(TestContext.Current.CancellationToken);
        });

        var mine = await _database.ReadAsync(p => p.GetAccessRightsAsync(UseCase, [Editors.ToString()]));

        mine.Select(r => r.ClassificationIdentifier).ShouldBe([Building]);
    }

    [Fact]
    public async Task The_helper_decides_on_the_projected_rights_group_by_group()
    {
        // Editors may write everything on Building they have a right on, Viewers only read it.
        await _database.ApplyAsync(
            Rights(UseCase, Editors, Building, (Height, AccessRights.Write)),
            Rights(UseCase, Viewers, Building, (Height, AccessRights.Read), (Name, AccessRights.Read)));

        var helper = new AccessRightHelper();
        var useCaseId = UseCase;
        List<string> editors = [Editors.ToString()];
        List<string> viewers = [Viewers.ToString()];
        List<string> both = [Editors.ToString(), Viewers.ToString()];

        var editorRights = await _database.ReadAsync(p => p.GetAccessRightsAsync(useCaseId, editors));
        var viewerRights = await _database.ReadAsync(p => p.GetAccessRightsAsync(useCaseId, viewers));
        var bothRights = await _database.ReadAsync(p => p.GetAccessRightsAsync(useCaseId, both));

        helper.CanCreate(Building, editors, editorRights, useCaseId).ShouldBeTrue();
        helper.CanCreate(Building, viewers, viewerRights, useCaseId).ShouldBeFalse();
        helper.CanGetMetadata(Building, viewers, viewerRights, useCaseId).ShouldBeTrue();
        helper.CanUpdate(Building, both, bothRights, useCaseId, Height).ShouldBeTrue();
        helper.CanUpdate(Building, both, bothRights, useCaseId, Name).ShouldBeFalse();
        helper.CanDeleteRelations(Building, Building, editors, editorRights, useCaseId).ShouldBeTrue();
        // Removing a relation follows drawing it: one writable side is enough.
        helper.CanDeleteRelations(Building, Building, viewers, viewerRights, useCaseId).ShouldBeFalse();
        helper.CanDeleteRelations(Building, Building, both, bothRights, useCaseId).ShouldBeTrue();
        helper.CanGetMetadata(Floor, both, bothRights, useCaseId).ShouldBeFalse();
    }

    [Fact]
    public async Task A_request_reads_the_rights_of_its_groups_once()
    {
        var ct = TestContext.Current.CancellationToken;
        await _database.ApplyAsync(Rights(UseCase, Editors, Building, (Height, AccessRights.Write)));

        await using var scope = _database.Services.CreateAsyncScope();
        var provider = scope.ServiceProvider.GetRequiredService<IAccessRightsProvider>();
        var first = await provider.GetAccessRightsAsync(UseCase, [Editors.ToString(), Viewers.ToString()], ct);

        await _database.ApplyAsync(Rights(UseCase, Viewers, Building, (Height, AccessRights.Read)));

        // The same groups in another order are the same question; the next request sees the change.
        (await provider.GetAccessRightsAsync(UseCase, [Viewers.ToString(), Editors.ToString()], ct)).ShouldBeSameAs(first);
        (await _database.ReadAsync(p => p.GetAccessRightsAsync(UseCase, [Editors.ToString(), Viewers.ToString()]))).Count.ShouldBe(2);
    }

    [Fact]
    public async Task Rights_on_some_classifications_hold_those_of_the_callers_groups_only()
    {
        await _database.ApplyAsync(
            Rights(UseCase, Editors, Building, (Height, AccessRights.Write)),
            Rights(UseCase, Editors, Floor, (Height, AccessRights.Read)),
            Rights(UseCase, Viewers, Building, (Name, AccessRights.Read)),
            Rights(OtherUseCase, Editors, Building, (Name, AccessRights.Write)));

        var rights = await _database.ReadAsync(p => p.GetAccessRightsAsync(UseCase, [Editors.ToString()], [Building]));
        var none = await _database.ReadAsync(p => p.GetAccessRightsAsync(UseCase, [Editors.ToString()], []));

        Rows(rights).ShouldBe([(Editors, Building, Height, PropertyRight.Write)]);
        none.ShouldBeEmpty();
    }

    [Fact]
    public async Task Rights_on_some_classifications_come_from_all_rights_read_before()
    {
        var ct = TestContext.Current.CancellationToken;
        await _database.ApplyAsync(
            Rights(UseCase, Editors, Building, (Height, AccessRights.Write)),
            Rights(UseCase, Editors, Floor, (Height, AccessRights.Read)));

        await using var scope = _database.Services.CreateAsyncScope();
        var provider = scope.ServiceProvider.GetRequiredService<IAccessRightsProvider>();
        await provider.GetAccessRightsAsync(UseCase, [Editors.ToString()], ct);
        await _database.ApplyAsync(Rights(UseCase, Editors, Floor, (Height, AccessRights.Write)));

        var floor = await provider.GetAccessRightsAsync(UseCase, [Editors.ToString()], [Floor], ct);

        Rows(floor).ShouldBe([(Editors, Floor, Height, PropertyRight.Read)]);
    }

    [Fact]
    public async Task Accessibilities_are_counted_per_classification()
    {
        await _database.ApplyAsync(
            Rights(UseCase, Editors, Building, (Height, AccessRights.Write), (Name, AccessRights.Write)),
            Rights(UseCase, Viewers, Building, (Height, AccessRights.Read)),
            Rights(UseCase, Editors, Floor, (Height, AccessRights.Write), (Name, AccessRights.Read)),
            Rights(UseCase, Viewers, "https://example.org/class/Site", (Name, AccessRights.Read)),
            Rights(OtherUseCase, Editors, "https://example.org/class/Land", (Name, AccessRights.Write)));
        await _database.ReadAsync<InstanceServiceDbContext, int>(db =>
        {
            db.DeactivatedClassifications.Add(new DeactivatedClassification { Identifier = "https://example.org/class/Site" });
            return db.SaveChangesAsync(TestContext.Current.CancellationToken);
        });

        var all = await _database.ReadAsync(p => p.GetUseCaseAccessibilitiesAsync(UseCase));
        var editors = await _database.ReadAsync(p => p.GetAccessibilitiesAsync(UseCase, [Editors.ToString()]));
        var nobody = await _database.ReadAsync(p => p.GetAccessibilitiesAsync(UseCase, ["not a group"]));

        all.ShouldBe(new Dictionary<string, Accessibility>
        {
            [Building] = Accessibility.ReadWrite,
            [Floor] = Accessibility.ReadWrite,
        }, ignoreOrder: true);
        editors.ShouldBe(new Dictionary<string, Accessibility>
        {
            [Building] = Accessibility.FullControl,
            [Floor] = Accessibility.ReadWrite,
        }, ignoreOrder: true);
        nobody.ShouldBeEmpty();
    }
}
