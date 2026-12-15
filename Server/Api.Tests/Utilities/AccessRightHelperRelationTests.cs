// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Api.Tests.Utilities.Faker;
using Gaeco.Instance.Api.Utilities;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Enums;
using Shouldly;

namespace Gaeco.Instance.Api.Tests.Utilities;

/// <summary>
/// Linking and unlinking two classifications follow one rule: both sides accessible, at least one
/// side writable. A user can thus always remove a relation they were allowed to create.
/// </summary>
public class AccessRightHelperRelationTests
{
    private const string Space = "https://identifier.buildingsmart.org/uri/buildingsmart/ifc/4.3/class/IfcSpace";
    private const string Lamp = "https://identifier.buildingsmart.org/uri/buildingsmart/ifc/4.3/class/IfcLamp";

    private readonly AccessRightHelper _helper = new();
    private readonly string _groupId = Guid.NewGuid().ToString();
    private readonly Guid _useCaseId = Guid.NewGuid();

    public static TheoryData<PropertyRight[], PropertyRight[], bool> Cases => new()
    {
        { [PropertyRight.Write], [PropertyRight.Write], true },
        { [PropertyRight.Write], [PropertyRight.Read], true },
        { [PropertyRight.Read], [PropertyRight.Write], true },
        { [PropertyRight.Read, PropertyRight.Write], [PropertyRight.Read], true },
        { [PropertyRight.Read], [PropertyRight.Read], false },
        { [PropertyRight.Write], [], false },
        { [], [PropertyRight.Write], false },
        { [PropertyRight.Write], [PropertyRight.None], false },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void CanDeleteRelations_FollowsTheSameRuleAsCreating(PropertyRight[] spaceRights, PropertyRight[] lampRights, bool expected)
    {
        var rights = RightsFor(Space, spaceRights).Concat(RightsFor(Lamp, lampRights)).ToList();

        _helper.CanCreateRelations(Space, Lamp, [_groupId], rights, _useCaseId).ShouldBe(expected);
        _helper.CanDeleteRelations(Space, Lamp, [_groupId], rights, _useCaseId).ShouldBe(expected);
    }

    [Fact]
    public void CanDeleteRelations_IgnoresTheRightsOfAnotherUseCase()
    {
        var rights = RightsFor(Space, PropertyRight.Write).Concat(RightsFor(Lamp, PropertyRight.Write));

        _helper.CanDeleteRelations(Space, Lamp, [_groupId], rights, Guid.NewGuid()).ShouldBeFalse();
    }

    [Fact]
    public void CanDeleteRelations_IgnoresTheRightsOfOtherGroups()
    {
        var rights = RightsFor(Space, PropertyRight.Write).Concat(RightsFor(Lamp, PropertyRight.Write));

        _helper.CanDeleteRelations(Space, Lamp, [Guid.NewGuid().ToString()], rights, _useCaseId).ShouldBeFalse();
    }

    private List<AccessRight> RightsFor(string classificationId, params PropertyRight[] rights) =>
        rights.Select(right => new AccessRightFaker()
            .WithClassificationId(classificationId)
            .WithUserGroupId(_groupId)
            .WithUseCaseId(_useCaseId)
            .WithRight(right)
            .Generate()).ToList();
}
