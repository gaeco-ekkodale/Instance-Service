// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gremlin.Net.Process.Traversal;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Infrastructure.Repositories;
using Gaeco.Instance.Infrastructure.Tests.TestUtils;
using Gaeco.Instance.Infrastructure.Tests.TestUtils.Collection;
using Gaeco.Instance.Infrastructure.Tests.TestUtils.Fixtures;
using Shouldly;

namespace Gaeco.Instance.Infrastructure.Tests.Repositories.InstanceRepositoryTests;

/// <summary>
/// The writes of graph events: staged per event with the stored metadata read up front by the
/// batch, and written together.
/// </summary>
[Collection(nameof(DatabaseTestCollection))]
[Trait("Category", "Integration")]
public class StagedWrites
{
    private const string Building = "https://ibpdi.org/ontology/2.0/Building";
    private const string HasAddress = "https://ibpdi.org/ontology/2.0/hasAddress";
    private const string BuildingName = "https://ibpdi.org/ontology/2.0/Building/Name";
    private static readonly Guid UseCase = Guid.Parse("0e5ac0de-0000-4000-8000-000000000001");

    private readonly GraphTraversalSource g;
    private readonly InstanceServiceDbContext dbContext;
    private readonly GremlinInstanceRepository instanceRepository;

    public StagedWrites(ArcadeDbDatabaseFixture graphFixture, DbContextFixture dbContextFixture)
    {
        g = graphFixture.TraversalSource;
        dbContext = dbContextFixture.DbContext;
        instanceRepository = new GremlinInstanceRepository(g, dbContext, ArcadeDbDatabaseFixture.Http);
    }

    [Fact]
    public async Task When_TheNodeIsNew_Then_ItIsCreatedAndReturned()
    {
        // Arrange
        var id = Guid.NewGuid().ToString();

        // Act
        var stored = instanceRepository.StageNode(
            null, id, Building, UseCase, "RIVERSIDE", new Dictionary<string, string?> { ["code"] = "1" });
        await instanceRepository.FlushStaged();

        // Assert
        stored.Id.ShouldBe(id);
        stored.Properties.ShouldBe(new Dictionary<string, string> { ["code"] = "1" });
        (await instanceRepository.GetMetadata(id))!.Properties.ShouldBe(new Dictionary<string, string> { ["code"] = "1" });
        (await VertexName(id)).ShouldBe("RIVERSIDE");
    }

    [Fact]
    public async Task When_NothingIsFlushed_Then_NothingIsWritten()
    {
        // Arrange
        var id = Guid.NewGuid().ToString();
        instanceRepository.StageNode(null, id, Building, UseCase, "RIVERSIDE", new Dictionary<string, string?>());

        // Act
        instanceRepository.DiscardStaged();
        await instanceRepository.FlushStaged();

        // Assert
        (await instanceRepository.GetMetadata(id)).ShouldBeNull();
        (await VertexName(id)).ShouldBeNull();
    }

    [Fact]
    public async Task When_TheNodeExists_Then_ItsValuesAndNameAreUpdatedInBothStores()
    {
        // Arrange
        var id = Guid.NewGuid().ToString();
        instanceRepository.StageNode(
            null, id, Building, UseCase, "RIVERSIDE", new Dictionary<string, string?> { ["code"] = "1", ["year"] = "1990" });
        await instanceRepository.FlushStaged();
        var existing = (await instanceRepository.GetMetadata([id]))[id];

        // Act
        var stored = instanceRepository.StageNode(
            existing, id, Building, UseCase, "Riverside II", new Dictionary<string, string?> { ["code"] = "2", ["year"] = null });
        await instanceRepository.FlushStaged();

        // Assert
        stored.ShouldBeSameAs(existing);
        var reread = await instanceRepository.GetMetadata(id);
        reread!.Name.ShouldBe("Riverside II");
        reread.Properties.ShouldBe(new Dictionary<string, string> { ["code"] = "2" });
        (await VertexName(id)).ShouldBe("Riverside II");
    }

    [Fact]
    public async Task When_ANewNodeIsUpdatedBeforeTheFlush_Then_ItIsCreatedWithTheLastState()
    {
        // Arrange
        var id = Guid.NewGuid().ToString();
        var staged = instanceRepository.StageNode(
            null, id, Building, UseCase, "Unnamed", new Dictionary<string, string?> { ["code"] = "1" });

        // Act: a state replaces the values, it does not add to them.
        instanceRepository.StageNode(staged, id, Building, UseCase, "RIVERSIDE", new Dictionary<string, string?> { ["year"] = "1990" }, version: 2);
        instanceRepository.StageName(staged, "RIVERSIDE II");
        await instanceRepository.FlushStaged();

        // Assert
        var reread = await instanceRepository.GetMetadata(id);
        reread!.Name.ShouldBe("RIVERSIDE II");
        reread.Version.ShouldBe(2);
        reread.Properties.ShouldBe(new Dictionary<string, string> { ["year"] = "1990" });
        (await VertexName(id)).ShouldBe("RIVERSIDE II");
    }

    [Fact]
    public async Task When_OnlyTheVertexIsMissing_Then_ItIsRestored()
    {
        // The shape an interrupted write leaves behind: the row is there, the vertex is not.
        // Arrange
        var id = Guid.NewGuid().ToString();
        instanceRepository.StageNode(null, id, Building, UseCase, "RIVERSIDE", new Dictionary<string, string?>());
        await instanceRepository.FlushStaged();
        await g.V().Has("Instance", "Id", id).Drop().Promise(t => t.Iterate());
        var existing = (await instanceRepository.GetMetadata([id]))[id];

        // Act
        instanceRepository.StageNode(existing, id, Building, UseCase, "RIVERSIDE", new Dictionary<string, string?>());
        await instanceRepository.FlushStaged();

        // Assert
        (await g.V().Has("Instance", "Id", id).Values<object>("ClassificationId").Promise(t => t.ToList()))
            .ShouldBe([Building]);
        (await VertexName(id)).ShouldBe("RIVERSIDE");
    }

    [Fact]
    public async Task When_OnlyTheRowIsMissing_Then_TheVertexIsNotDuplicated()
    {
        // The other half an interrupted write can leave: the vertex is there, the row is not.
        // Arrange
        var id = Guid.NewGuid().ToString();
        await g.AddV("Instance").Property("Id", id).Property("Name", "Unnamed").Property("ClassificationId", Building)
            .Promise(t => t.Iterate());

        // Act
        instanceRepository.StageNode(null, id, Building, UseCase, "RIVERSIDE", new Dictionary<string, string?>());
        await instanceRepository.FlushStaged();

        // Assert
        (await instanceRepository.GetMetadata(id)).ShouldNotBeNull();
        (await g.V().Has("Instance", "Id", id).Values<string>("Name").Promise(t => t.ToList())).ShouldBe(["RIVERSIDE"]);
    }

    [Fact]
    public async Task When_NodesAndTheirRelationsAreFlushedTogether_Then_EveryEdgeIsDrawnOnce()
    {
        // Arrange: more of each than one traversal writes, and one edge staged twice.
        var ids = Enumerable.Range(0, 450).Select(_ => Guid.NewGuid().ToString()).ToList();
        foreach (var id in ids)
            instanceRepository.StageNode(null, id, Building, UseCase, "Unnamed", new Dictionary<string, string?>());
        for (var i = 1; i < ids.Count; i++)
            instanceRepository.StageRelation(ids[i - 1], ids[i], HasAddress);
        instanceRepository.StageRelation(ids[0], ids[1], HasAddress);

        // Act
        await instanceRepository.FlushStaged();

        // Assert
        (await instanceRepository.GetMetadata(ids)).Count.ShouldBe(ids.Count);
        (await g.V().Has("Instance", "Id", P.Within(ids)).Count().Promise(t => t.Next())).ShouldBe(ids.Count);
        (await g.V().Has("Instance", "Id", P.Within(ids)).OutE(HasAddress).Count().Promise(t => t.Next()))
            .ShouldBe(ids.Count - 1);
    }

    [Fact]
    public async Task When_AnEdgeIsThereAlready_Then_ItIsNotDrawnAgain()
    {
        // Arrange
        var subject = Guid.NewGuid().ToString();
        var target = Guid.NewGuid().ToString();
        instanceRepository.StageNode(null, subject, Building, UseCase, "A", new Dictionary<string, string?>());
        instanceRepository.StageNode(null, target, Building, UseCase, "B", new Dictionary<string, string?>());
        instanceRepository.StageRelation(subject, target, HasAddress);
        await instanceRepository.FlushStaged();

        // Act
        instanceRepository.StageRelation(subject, target, HasAddress);
        await instanceRepository.FlushStaged();

        // Assert
        (await g.V().Has("Instance", "Id", subject).OutE(HasAddress).Count().Promise(t => t.Next())).ShouldBe(1);
    }

    [Fact]
    public async Task When_SeveralNodesAreReadAtOnce_Then_OnlyTheExistingOnesAreReturned()
    {
        // Arrange
        var first = Guid.NewGuid().ToString();
        var second = Guid.NewGuid().ToString();
        instanceRepository.StageNode(null, first, Building, UseCase, "A", new Dictionary<string, string?>());
        instanceRepository.StageNode(null, second, Building, UseCase, "B", new Dictionary<string, string?>());
        await instanceRepository.FlushStaged();

        // Act
        var found = await instanceRepository.GetMetadata([first, second, Guid.NewGuid().ToString()]);

        // Assert
        found.Keys.ShouldBe([first, second], ignoreOrder: true);
    }

    [Fact]
    public async Task When_NodesAreReadWithoutValues_Then_TheyCarryTheirNameVersionAndStatusOnly()
    {
        // Arrange
        var id = Guid.NewGuid().ToString();
        instanceRepository.StageNode(null, id, Building, UseCase, "RIVERSIDE", new Dictionary<string, string?> { ["code"] = "1" });
        await instanceRepository.FlushStaged();

        // Act
        var found = await instanceRepository.GetMetadataWithoutValues([id, Guid.NewGuid().ToString()]);

        // Assert
        found.Keys.ShouldBe([id]);
        var node = found[id];
        node.Name.ShouldBe("RIVERSIDE");
        node.ClassificationId.ShouldBe(Building);
        node.Status.ShouldBe(InstanceStatus.Active);
        node.Properties.ShouldBeEmpty();
    }

    [Fact]
    public async Task When_ANodeIsRenamed_Then_BothStoresCarryTheName()
    {
        // Arrange
        var id = Guid.NewGuid().ToString();
        instanceRepository.StageNode(null, id, Building, UseCase, "Unnamed", new Dictionary<string, string?>());
        await instanceRepository.FlushStaged();
        var existing = (await instanceRepository.GetMetadata([id]))[id];

        // Act
        instanceRepository.StageName(existing, "RIVERSIDE");
        await instanceRepository.FlushStaged();

        // Assert
        existing.Name.ShouldBe("RIVERSIDE");
        (await instanceRepository.GetMetadata(id))!.Name.ShouldBe("RIVERSIDE");
        (await VertexName(id)).ShouldBe("RIVERSIDE");
    }

    [Fact]
    public async Task When_TheNameValueOfANodeIsGone_Then_ItsNameFallsBack()
    {
        // A source withdrew its values and asserted the node again without them.
        // Arrange
        var id = Guid.NewGuid().ToString();
        instanceRepository.StageNode(null, id, Building, UseCase, "RIVERSIDE", new Dictionary<string, string?> { [BuildingName] = "RIVERSIDE" });
        await instanceRepository.FlushStaged();
        var existing = (await instanceRepository.GetMetadata([id]))[id];

        // Act
        instanceRepository.StageNode(existing, id, Building, UseCase, InstanceNaming.Fallback, new Dictionary<string, string?>(), version: 2);
        await instanceRepository.FlushStaged();

        // Assert
        (await instanceRepository.GetMetadata(id))!.Name.ShouldBe(InstanceNaming.Fallback);
        (await VertexName(id)).ShouldBe(InstanceNaming.Fallback);
    }

    [Fact]
    public async Task When_ANodeWithABorrowedNameGetsAStateWithoutAName_Then_ItKeepsTheBorrowedName()
    {
        // Arrange
        var id = Guid.NewGuid().ToString();
        instanceRepository.StageNode(null, id, Building, UseCase, InstanceNaming.Fallback, new Dictionary<string, string?> { ["code"] = "1" });
        await instanceRepository.FlushStaged();
        var existing = (await instanceRepository.GetMetadata([id]))[id];
        instanceRepository.StageName(existing, "Borrowed");
        await instanceRepository.FlushStaged();

        // Act
        instanceRepository.StageNode(existing, id, Building, UseCase, InstanceNaming.Fallback, new Dictionary<string, string?> { ["code"] = "2" }, version: 2);
        await instanceRepository.FlushStaged();

        // Assert
        (await instanceRepository.GetMetadata(id))!.Name.ShouldBe("Borrowed");
        (await VertexName(id)).ShouldBe("Borrowed");
    }

    [Fact]
    public async Task When_ANodeIsArchived_Then_ItKeepsItsVertexButIsLeftOutOfTheReads()
    {
        // Arrange
        var id = Guid.NewGuid().ToString();
        var classification = $"Building-{Guid.NewGuid()}";
        instanceRepository.StageNode(null, id, classification, UseCase, "RIVERSIDE", new Dictionary<string, string?> { ["code"] = "1" });
        await instanceRepository.FlushStaged();
        var existing = (await instanceRepository.GetMetadata([id]))[id];

        // Act
        instanceRepository.StageNode(existing, id, classification, UseCase, "RIVERSIDE", new Dictionary<string, string?> { ["code"] = "1" },
            status: InstanceStatus.Archived, version: 2);
        await instanceRepository.FlushStaged();

        // Assert
        (await VertexName(id)).ShouldBe("RIVERSIDE");
        (await instanceRepository.GetGraph(UseCase, [classification])).Instances.ShouldBeEmpty();
        (await instanceRepository.GetInstances(UseCase, [classification])).ShouldBeEmpty();
        (await instanceRepository.SearchInstances(UseCase, [classification], "RIVERSIDE", 10)).ShouldBeEmpty();
        (await instanceRepository.CountInstances(UseCase, [classification])).ShouldBeEmpty();
        (await instanceRepository.GetArchived(UseCase, [classification], 10)).ShouldHaveSingleItem().Id.ShouldBe(id);
        (await instanceRepository.GetInstance(id))!.Status.ShouldBe(InstanceStatus.Archived);
    }

    private async Task<string?> VertexName(string id) =>
        (await g.V().Has("Instance", "Id", id).Values<string>("Name").Promise(t => t.ToList())).SingleOrDefault();
}
