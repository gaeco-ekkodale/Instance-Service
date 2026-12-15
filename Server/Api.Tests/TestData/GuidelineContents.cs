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

/// <summary>
/// Guideline content as the guideline reconstruction hands it to the readers of the API.
/// </summary>
public static class GuidelineContents
{
    private static readonly PropertySetContent Common = new() { Identifier = "common", Name = "Common" };
    private static readonly PropertySetContent Dimensions = new() { Identifier = "dimensions", Name = "Dimensions" };

    /// <summary>
    /// A classification with a property of every kind, in guideline order:
    /// <list type="bullet">
    /// <item><c>status</c>: an enum property whose assignment preselects <c>e-new</c>.</item>
    /// <item><c>material</c>: an enum property without an assignment.</item>
    /// <item><c>height</c>: a bounded simple property whose simple assignment restates only the upper bound.</item>
    /// <item><c>width</c>: a bounded simple property with a plain assignment, so its own bounds apply; no property set.</item>
    /// <item><c>zone</c>: a tree property.</item>
    /// <item><c>level</c>: a super-enum property with a storage type the service does not know.</item>
    /// <item><c>future</c>: a property of a kind the service does not know, with a lower bound; no property set.</item>
    /// <item><c>orphan</c>: a classification property whose property is missing from the projection; no property set.</item>
    /// </list>
    /// </summary>
    /// <param name="identifier">The identifier of the classification.</param>
    public static ClassificationContent EveryKind(string identifier) => new()
    {
        Identifier = identifier,
        Name = "Building",
        Properties =
        [
            new ClassificationPropertyContent
            {
                Identifier = "status",
                PropertySet = Common,
                Property = new PropertyContent
                {
                    Identifier = "status",
                    Name = "Status",
                    Kind = PropertyKinds.Enum,
                    StorageType = "String",
                    Enums =
                    [
                        new EnumItemContent { Id = "e-new", Name = "New", Values = new Dictionary<string, string> { ["de"] = "Neu", ["en"] = "New" } },
                        new EnumItemContent { Id = "e-old", Name = "Old", Values = new Dictionary<string, string> { ["de"] = "Alt" } }
                    ]
                },
                Assignment = new PropertyAssignmentContent { Kind = AssignmentKinds.Enum, SelectedEnumId = "e-new" }
            },
            new ClassificationPropertyContent
            {
                Identifier = "material",
                PropertySet = Common,
                Property = new PropertyContent
                {
                    Identifier = "material",
                    Name = "Material",
                    Kind = PropertyKinds.Enum,
                    StorageType = "String",
                    Enums =
                    [
                        new EnumItemContent { Id = "m-1", Values = new Dictionary<string, string> { ["de"] = "Holz" } },
                        new EnumItemContent { Id = "m-2", Values = new Dictionary<string, string> { ["de"] = "Metall" } }
                    ]
                }
            },
            new ClassificationPropertyContent
            {
                Identifier = "height",
                PropertySet = Dimensions,
                Property = new PropertyContent
                {
                    Identifier = "height",
                    Name = "Height",
                    Kind = PropertyKinds.Simple,
                    StorageType = "Real",
                    Min = "0",
                    Max = "100"
                },
                Assignment = new PropertyAssignmentContent { Kind = AssignmentKinds.Simple, Max = "50" }
            },
            new ClassificationPropertyContent
            {
                Identifier = "width",
                Property = new PropertyContent
                {
                    Identifier = "width",
                    Name = "Width",
                    Kind = PropertyKinds.Simple,
                    StorageType = "Integer",
                    Min = "1",
                    Max = "9"
                },
                Assignment = new PropertyAssignmentContent { Kind = AssignmentKinds.Plain }
            },
            new ClassificationPropertyContent
            {
                Identifier = "zone",
                PropertySet = Dimensions,
                Property = new PropertyContent
                {
                    Identifier = "zone",
                    Name = "Zone",
                    Kind = PropertyKinds.Tree,
                    StorageType = "Date",
                    Item = new ComplexDataItemContent { Identifier = "zones", Path = "zones.csv" }
                }
            },
            new ClassificationPropertyContent
            {
                Identifier = "level",
                PropertySet = Common,
                Property = new PropertyContent
                {
                    Identifier = "level",
                    Name = "Level",
                    Kind = PropertyKinds.SuperEnum,
                    StorageType = "Decimal",
                    Level = 2
                },
                Assignment = new PropertyAssignmentContent
                {
                    Kind = AssignmentKinds.SuperEnum,
                    Parent = new ClassificationPropertyReference { ClassificationIdentifier = identifier, ClassificationPropertyId = "cp-zone" }
                }
            },
            new ClassificationPropertyContent
            {
                Identifier = "future",
                Property = new PropertyContent
                {
                    Identifier = "future",
                    Name = "Future",
                    Kind = "Matrix",
                    StorageType = "Boolean",
                    Min = "3"
                }
            },
            new ClassificationPropertyContent
            {
                Identifier = "orphan"
            }
        ]
    };
}
