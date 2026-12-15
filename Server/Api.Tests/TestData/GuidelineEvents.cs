// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Guideline.Contracts;

namespace Gaeco.Instance.Api.Tests.TestData;

/// <summary>Guideline events of the <c>Gaeco.Guideline.Contracts</c> contract, to seed the projection with.</summary>
public static class GuidelineEvents
{
    /// <summary>A guideline id, as the GuidelineService assigns them.</summary>
    public static readonly Guid GuidelineA = Guid.Parse("8a3c1f2e-5b7d-4e9a-b1c3-2d4e6f8a0b1c");

    /// <summary>Another guideline id.</summary>
    public static readonly Guid GuidelineB = Guid.Parse("1f0e2d3c-4b5a-6978-8796-a5b4c3d2e1f0");

    /// <summary>The header of a guideline.</summary>
    public static GuidelineUpserted Header(Guid guidelineId, string name) => new()
    {
        GuidelineId = guidelineId,
        Name = name,
        Guideline = new GuidelineElement { Identifier = "ifc", Version = "4.3" },
        Domain = new GuidelineElement { Id = "domain-1", Identifier = "ifc-domain", Version = "4.3", Status = "Active" }
    };

    /// <summary>A classification of a guideline.</summary>
    public static ClassificationUpserted Upserted(Guid guidelineId, ClassificationContent classification) => new()
    {
        GuidelineId = guidelineId,
        Classification = classification
    };

    /// <summary>The deletion of a classification.</summary>
    public static ClassificationDeleted Deleted(Guid guidelineId, string classificationId) => new()
    {
        GuidelineId = guidelineId,
        ClassificationIdentifier = classificationId
    };

    /// <summary>
    /// A wall with an enum property preselecting a value, and a bounded simple property whose
    /// classification property identifier differs from its property's.
    /// </summary>
    public static ClassificationContent Wall(string identifier = "wall") => new()
    {
        Identifier = identifier,
        Name = "Wall",
        Code = "IfcWall",
        Status = "Active",
        Parent = "building-element",
        Properties =
        [
            new ClassificationPropertyContent
            {
                Id = "cp-1",
                Identifier = "status",
                IsRequired = true,
                SortNumber = 1,
                PropertySet = new PropertySetContent { Identifier = "common", Name = "Common" },
                Property = new PropertyContent
                {
                    Identifier = "status",
                    Name = "Status",
                    Kind = PropertyKinds.Enum,
                    StorageType = "String",
                    Enums =
                    [
                        new EnumItemContent { Id = "e-new", Name = "New", Values = new Dictionary<string, string> { ["de"] = "Neu" } },
                        new EnumItemContent { Id = "e-old", Name = "Old" }
                    ]
                },
                Assignment = new PropertyAssignmentContent { Kind = AssignmentKinds.Enum, SelectedEnumId = "e-new", FreeTextEnabled = true }
            },
            new ClassificationPropertyContent
            {
                Id = "cp-2",
                Identifier = "height-of-wall",
                SortNumber = 2,
                Property = new PropertyContent
                {
                    Identifier = "height",
                    Name = "Height",
                    Kind = PropertyKinds.Simple,
                    StorageType = "Real",
                    Max = "100"
                },
                Assignment = new PropertyAssignmentContent { Kind = AssignmentKinds.Simple, Min = "0", MinIsInclusive = true }
            }
        ]
    };
}
