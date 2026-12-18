// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Api.Mapping;
using Gaeco.Instance.Api.Services;
using Gaeco.Instance.Domain.Repositories;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Enums;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Gaeco.Instance.Api.Tests.Mapping;

using Instance = Gaeco.Instance.Domain.Models.Instance;

/// <summary>
/// The graph DTO carries the accessibility of every node and the names resolved from the stored
/// guidelines, falling back to the classification ID when a name is unknown.
/// </summary>
public class GraphMapperTests
{
    private const string Building = "https://ibpdi.datacat.org/class/Building";
    private const string Unknown = "https://example.org/class/Unknown";

    private readonly IGuidelineReconstructionService _reconstruction = Substitute.For<IGuidelineReconstructionService>();

    public GraphMapperTests()
    {
        _reconstruction.GetClassificationNamesAsync(Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, string> { [Building] = "Building" });
        _reconstruction.GetClassificationSummariesAsync(Arg.Any<CancellationToken>())
            .Returns(new List<ClassificationSummary>
            {
                new(Building, "Building", "IBPDI"),
                new(Building, "Building", "Second guideline")
            });
    }

    [Fact]
    public async Task Nodes_CarryAccessibilityAndResolvedNames()
    {
        var instance = new Instance { Id = "i1", Name = "RIVERSIDE", ClassificationId = Building };

        var graph = await new GraphMapper(_reconstruction).ToDtoAsync(
            [(instance, Accessibility.ReadWrite)], [], TestContext.Current.CancellationToken);

        var node = graph.Instances.ShouldHaveSingleItem();
        node.Id.ShouldBe("i1");
        node.Name.ShouldBe("RIVERSIDE");
        node.ClassificationId.ShouldBe(Building);
        node.ClassificationName.ShouldBe("Building");
        node.GuidelineName.ShouldBe("IBPDI");
        node.Accessibility.ShouldBe(Accessibility.ReadWrite);
    }

    [Fact]
    public async Task AnUnknownClassification_FallsBackToItsId_AndHasNoGuidelineName()
    {
        var instance = new Instance { Id = "i2", Name = "X", ClassificationId = Unknown };

        var graph = await new GraphMapper(_reconstruction).ToDtoAsync(
            [(instance, Accessibility.ReadOnly)], [], TestContext.Current.CancellationToken);

        var node = graph.Instances.ShouldHaveSingleItem();
        node.ClassificationName.ShouldBe(Unknown);
        node.GuidelineName.ShouldBeEmpty();
    }

    [Fact]
    public async Task Relations_AreMappedToTheReadModel()
    {
        var relation = new InstanceRelation { SubjectId = "s", ObjectId = "o", PredicateUri = "p", Label = "Has" };

        var graph = await new GraphMapper(_reconstruction).ToDtoAsync([], [relation], TestContext.Current.CancellationToken);

        var dto = graph.Relations.ShouldHaveSingleItem();
        dto.SubjectId.ShouldBe("s");
        dto.ObjectId.ShouldBe("o");
        dto.PredicateUri.ShouldBe("p");
        dto.Label.ShouldBe("Has");
    }
}
