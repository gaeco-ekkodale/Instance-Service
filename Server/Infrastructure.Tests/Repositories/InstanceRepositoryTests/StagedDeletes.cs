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
using Gaeco.Instance.Infrastructure.Repositories;
using Gaeco.Instance.Infrastructure.Tests.TestUtils;
using Gaeco.Instance.Infrastructure.Tests.TestUtils.Collection;
using Gaeco.Instance.Infrastructure.Tests.TestUtils.Fixtures;
using Microsoft.EntityFrameworkCore;
using Shouldly;

namespace Gaeco.Instance.Infrastructure.Tests.Repositories.InstanceRepositoryTests;

/// <summary>
/// The deletions of graph events: staged per event and written together, in both stores, whether
/// the instance or edge exists or not.
/// </summary>
[Collection(nameof(DatabaseTestCollection))]
[Trait("Category", "Integration")]
public class StagedDeletes : IAsyncLifetime
{
    private const string Building = "https://ibpdi.org/ontology/2.0/Building";
    private const string HasAddress = "https://ibpdi.org/ontology/2.0/hasAddress";
    private const string HasOwner = "https://ibpdi.org/ontology/2.0/hasOwner";
    private static readonly Guid UseCase = Guid.Parse("0e5ac0de-0000-4000-8000-000000000001");

    private readonly GraphTraversalSource g;

    // PostgreSQL rather than the collection's in-memory DbContext: the metadata rows are deleted with
    // ExecuteDelete, which needs a relational provider.
    private string connectionString = string.Empty;
    private InstanceServiceDbContext dbContext = null!;
    private GremlinInstanceRepository instanceRepository = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public StagedDeletes(ArcadeDbDatabaseFixture graphFixture)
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
    public async Task When_ManyNodesAreDeletedTogether_Then_TheyGoFromBothStoresWithTheirEdges()
    {
        // Arrange: more than one traversal drops, in a chain whose every other node is deleted.
        var ids = await Created(450);
        for (var i = 1; i < ids.Count; i++)
            instanceRepository.StageRelation(ids[i - 1], ids[i], HasAddress);
        await instanceRepository.FlushStaged(Ct);
        var deleted = ids.Where((_, i) => i % 2 == 0).ToList();
        var kept = ids.Where((_, i) => i % 2 == 1).ToList();

        // Act
        foreach (var id in deleted)
            instanceRepository.StageDeleteInstance(id);
        await instanceRepository.FlushStaged(Ct);

        // Assert
        (await instanceRepository.GetMetadata(ids, Ct)).Keys.ShouldBe(kept, ignoreOrder: true);
        (await g.V().Has("Instance", "Id", P.Within(ids)).Values<string>("Id").Promise(t => t.ToList(), Ct))
            .ShouldBe(kept, ignoreOrder: true);
        (await g.V().Has("Instance", "Id", P.Within(kept)).BothE().Count().Promise(t => t.Next(), Ct)).ShouldBe(0);
    }

    [Fact]
    public async Task When_TheNodeIsGoneOrHalfThere_Then_WhatIsLeftIsDeletedWithoutAnError()
    {
        // Arrange: one never existed, one has only its row, one only its vertex.
        var missing = Guid.NewGuid().ToString();
        var rowOnly = (await Created(1))[0];
        await g.V().Has("Instance", "Id", rowOnly).Drop().Promise(t => t.Iterate(), Ct);
        var vertexOnly = Guid.NewGuid().ToString();
        await g.AddV("Instance").Property("Id", vertexOnly).Property("Name", "Unnamed").Property("ClassificationId", Building)
            .Promise(t => t.Iterate(), Ct);

        // Act
        instanceRepository.StageDeleteInstance(missing);
        instanceRepository.StageDeleteInstance(rowOnly);
        instanceRepository.StageDeleteInstance(vertexOnly);
        await instanceRepository.FlushStaged(Ct);

        // Assert
        (await instanceRepository.GetMetadata([missing, rowOnly, vertexOnly], Ct)).ShouldBeEmpty();
        (await g.V().Has("Instance", "Id", P.Within(missing, rowOnly, vertexOnly)).Count().Promise(t => t.Next(), Ct)).ShouldBe(0);
    }

    [Fact]
    public async Task When_RelationsAreDeletedTogether_Then_OnlyThoseEdgesGo()
    {
        // Arrange: the same pair related twice, and a relation of the same type to another node.
        var ids = await Created(3);
        instanceRepository.StageRelation(ids[0], ids[1], HasAddress);
        instanceRepository.StageRelation(ids[0], ids[1], HasOwner);
        instanceRepository.StageRelation(ids[0], ids[2], HasAddress);
        instanceRepository.StageRelation(ids[1], ids[2], HasAddress);
        await instanceRepository.FlushStaged(Ct);

        // Act: two drawn, one never drawn.
        instanceRepository.StageDeleteRelation(ids[0], ids[1], HasAddress);
        instanceRepository.StageDeleteRelation(ids[1], ids[2], HasAddress);
        instanceRepository.StageDeleteRelation(ids[2], ids[0], HasAddress);
        await instanceRepository.FlushStaged(Ct);

        // Assert
        (await Edges(ids)).ShouldBe([$"{ids[0]} {HasOwner} {ids[1]}", $"{ids[0]} {HasAddress} {ids[2]}"], ignoreOrder: true);
        (await instanceRepository.GetMetadata(ids, Ct)).Count.ShouldBe(3);
    }

    [Fact]
    public async Task When_AnInstanceIsStagedForWritingAndDeleting_Then_StagingTheSecondThrows()
    {
        // A flush deletes before it writes, so both in one flush would lose their order.
        // Arrange
        var written = Guid.NewGuid().ToString();
        var deleted = Guid.NewGuid().ToString();
        instanceRepository.StageNode(null, written, Building, UseCase, "RIVERSIDE", new Dictionary<string, string?>());
        instanceRepository.StageDeleteInstance(deleted);

        // Act & Assert
        Should.Throw<InvalidOperationException>(() => instanceRepository.StageDeleteInstance(written));
        Should.Throw<InvalidOperationException>(() =>
            instanceRepository.StageNode(null, deleted, Building, UseCase, "RIVERSIDE", new Dictionary<string, string?>()));
        instanceRepository.StageRelation(written, deleted, HasAddress);
        Should.Throw<InvalidOperationException>(() => instanceRepository.StageDeleteRelation(written, deleted, HasAddress));
    }

    private async Task<List<string>> Created(int count)
    {
        var ids = Enumerable.Range(0, count).Select(_ => Guid.NewGuid().ToString()).ToList();
        foreach (var id in ids)
            instanceRepository.StageNode(null, id, Building, UseCase, "Unnamed", new Dictionary<string, string?>());
        await instanceRepository.FlushStaged(Ct);
        return ids;
    }

    /// <summary>The edges leaving <paramref name="ids"/>, as "subject predicate object".</summary>
    private async Task<List<string>> Edges(List<string> ids)
    {
        var edges = await g.V().Has("Instance", "Id", P.Within(ids)).OutE()
            .Project<object>("s", "p", "o")
            .By(__.OutV().Values<object>("Id"))
            .By(T.Label)
            .By(__.InV().Values<object>("Id"))
            .Promise(t => t.ToList(), Ct);

        return edges.Select(e => $"{e!["s"]} {e["p"]} {e["o"]}").ToList();
    }
}
