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
/// An archived instance keeps its edges in the graph; every read leaves them out until it is
/// restored.
/// </summary>
[Collection(nameof(DatabaseTestCollection))]
[Trait("Category", "Integration")]
public class ArchivedEdges : IAsyncLifetime
{
    private static readonly Guid UseCase = Guid.Parse("0e5ac0de-0000-4000-8000-000000000001");

    private readonly GraphTraversalSource g;

    // PostgreSQL rather than the collection's in-memory DbContext: the reads join the metadata and
    // the deletions use ExecuteDelete, as in production.
    private string connectionString = string.Empty;
    private InstanceServiceDbContext dbContext = null!;
    private GremlinInstanceRepository instanceRepository = null!;

    // Unique per test, so the shared database's other content does not count.
    private readonly string building = $"Building-{Guid.NewGuid()}";
    private readonly string storey = $"Storey-{Guid.NewGuid()}";
    private readonly string space = $"Space-{Guid.NewGuid()}";

    private string[] Classifications => [building, storey, space];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ArchivedEdges(ArcadeDbDatabaseFixture graphFixture)
    {
        g = graphFixture.TraversalSource;
    }

    public async ValueTask InitializeAsync()
    {
        connectionString = await PostgresDatabaseFixture.CreateDatabaseAsync();
        dbContext = PostgresDatabaseFixture.CreateContext(connectionString);
        instanceRepository = new GremlinInstanceRepository(g, dbContext, ArcadeDbDatabaseFixture.Http);
    }

    public async ValueTask DisposeAsync()
    {
        await dbContext.DisposeAsync();
        await PostgresDatabaseFixture.DropDatabaseAsync(connectionString);
    }

    [Fact]
    public async Task When_AnInstanceIsArchived_Then_ItKeepsItsEdges_ButEveryReadLeavesThemOut()
    {
        // Arrange
        var (riverside, eg, room) = await BuildingStoreySpace();

        // Act
        await SetStatus(eg, InstanceStatus.Archived, version: 2);

        // Assert
        (await EdgeCount(eg)).ShouldBe(2);

        var graph = await instanceRepository.GetGraph(UseCase, Classifications, Ct);
        graph.Instances.Select(i => i.Id).ShouldBe([riverside, room], ignoreOrder: true);
        graph.Relations.ShouldBeEmpty();

        var part = await instanceRepository.GetGraphPart(UseCase, [riverside, room], Classifications, Ct);
        part.Instances.Select(i => i.Id).ShouldBe([riverside, room], ignoreOrder: true);
        part.Relations.ShouldBeEmpty();

        var neighbourhood = await instanceRepository.GetNeighbourhood(UseCase, riverside, Classifications, limit: 10, Ct);
        neighbourhood!.Neighbours.ShouldBeEmpty();
        neighbourhood.Relations.ShouldBeEmpty();
        neighbourhood.NeighbourCount.ShouldBe(0);

        (await instanceRepository.GetInstances(UseCase, Classifications, ct: Ct)).SelectMany(i => i.Relations).ShouldBeEmpty();
        (await instanceRepository.GetInstances(ct: Ct)).Single(i => i.Id == riverside).Relations.ShouldBeEmpty();
        (await instanceRepository.GetInstance(riverside, Ct))!.Relations.ShouldBeEmpty();
        (await instanceRepository.GetInstance(eg, Ct))!.Relations.ShouldBeEmpty();
        (await instanceRepository.CountRelations(UseCase, Classifications, Ct)).ShouldBeEmpty();
    }

    [Fact]
    public async Task When_AnArchivedInstanceIsRestored_Then_ItsEdgesAreReadAgain()
    {
        // Arrange
        var (riverside, eg, room) = await BuildingStoreySpace();
        await SetStatus(eg, InstanceStatus.Archived, version: 2);

        // Act
        await SetStatus(eg, InstanceStatus.Active, version: 3);

        // Assert
        (await instanceRepository.GetGraph(UseCase, Classifications, Ct)).Relations
            .Select(r => (r.SubjectId, r.PredicateUri, r.ObjectId))
            .ShouldBe([(riverside, "hasStorey", eg), (eg, "hasSpace", room)], ignoreOrder: true);
        (await instanceRepository.GetGraphPart(UseCase, [eg], Classifications, Ct)).Relations.Count.ShouldBe(2);
        (await instanceRepository.GetNeighbourhood(UseCase, riverside, Classifications, limit: 10, Ct))!.Neighbours
            .ShouldHaveSingleItem().Id.ShouldBe(eg);
        (await instanceRepository.GetInstance(riverside, Ct))!.Relations.ShouldHaveSingleItem().ObjectId.ShouldBe(eg);
        (await instanceRepository.CountRelations(UseCase, Classifications, Ct)).Sum(link => link.Count).ShouldBe(2);
    }

    [Fact]
    public async Task When_AnArchivedInstanceIsDeleted_Then_ItsEdgesGoWithIt()
    {
        // Arrange
        var (riverside, eg, room) = await BuildingStoreySpace();
        await SetStatus(eg, InstanceStatus.Archived, version: 2);

        // Act
        instanceRepository.StageDeleteInstance(eg);
        await instanceRepository.FlushStaged(Ct);

        // Assert
        (await EdgeCount(riverside)).ShouldBe(0);
        (await EdgeCount(room)).ShouldBe(0);
        (await instanceRepository.GetMetadata(eg, Ct)).ShouldBeNull();
    }

    /// <summary>A building with a storey with a space, all active.</summary>
    private async Task<(string Building, string Storey, string Space)> BuildingStoreySpace()
    {
        var riverside = Stage(building, "RIVERSIDE");
        var eg = Stage(storey, "EG");
        var room = Stage(space, "Space 1");
        instanceRepository.StageRelation(UseCase, riverside, eg, "hasStorey");
        instanceRepository.StageRelation(UseCase, eg, room, "hasSpace");
        await instanceRepository.FlushStaged(Ct);
        return (riverside, eg, room);
    }

    private string Stage(string classificationId, string name)
    {
        var id = Guid.NewGuid().ToString();
        instanceRepository.StageNode(null, id, classificationId, UseCase, name, new Dictionary<string, string?>());
        return id;
    }

    /// <summary>Stages the instance in a new version with the status, as the applier does, and flushes.</summary>
    private async Task SetStatus(string id, string status, long version)
    {
        var existing = (await instanceRepository.GetMetadata([id], Ct))[id];
        instanceRepository.StageNode(existing, id, existing.ClassificationId, UseCase, existing.Name, new Dictionary<string, string?>(),
            status: status, version: version);
        await instanceRepository.FlushStaged(Ct);
    }

    private async Task<long> EdgeCount(string id) =>
        await g.V().Has("Instance", "Id", id).BothE().Count().Promise(t => t.Next(), Ct);
}
