// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Domain.Models;
using Gremlin.Net.Process.Traversal;
using Gaeco.Instance.Infrastructure.Repositories;
using Gaeco.Instance.Infrastructure.Tests.TestUtils;
using Gaeco.Instance.Infrastructure.Tests.TestUtils.Collection;
using Gaeco.Instance.Infrastructure.Tests.TestUtils.Fixtures;
using Microsoft.EntityFrameworkCore;
using Shouldly;

namespace Gaeco.Instance.Infrastructure.Tests.Repositories.InstanceRepositoryTests;

/// <summary>
/// The graph of one use case is read while the nodes of another one are deleted, as when the state
/// topic deletes a use case: the reads share classifications and step onto records deleted
/// meanwhile, and are read again rather than failing with "Record … not found".
/// </summary>
[Collection(nameof(DatabaseTestCollection))]
[Trait("Category", "Integration")]
public class ReadsDuringDeletes : IAsyncLifetime
{
    private const string Building = "https://ibpdi.org/ontology/2.0/Building";
    private const string Address = "https://ibpdi.org/ontology/2.0/Address";
    private const string HasAddress = "https://ibpdi.org/ontology/2.0/hasAddress";

    private readonly GraphTraversalSource g;
    private string writeDatabase = string.Empty;
    private string readDatabase = string.Empty;
    private InstanceServiceDbContext writeContext = null!;
    private InstanceServiceDbContext readContext = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ReadsDuringDeletes(ArcadeDbDatabaseFixture graphFixture)
    {
        g = graphFixture.TraversalSource;
    }

    public async ValueTask InitializeAsync()
    {
        // The writer and the reader are two replicas, each with a database of its own.
        writeDatabase = await PostgresDatabaseFixture.CreateDatabaseAsync();
        readDatabase = await PostgresDatabaseFixture.CreateDatabaseAsync();
        writeContext = PostgresDatabaseFixture.CreateContext(writeDatabase);
        readContext = PostgresDatabaseFixture.CreateContext(readDatabase);
    }

    public async ValueTask DisposeAsync()
    {
        await writeContext.DisposeAsync();
        await readContext.DisposeAsync();
        await PostgresDatabaseFixture.DropDatabaseAsync(writeDatabase);
        await PostgresDatabaseFixture.DropDatabaseAsync(readDatabase);
    }

    [Fact]
    public async Task When_TheNodesOfAnotherUseCaseAreDeletedMeanwhile_Then_TheGraphIsReadWithoutFailing()
    {
        // Arrange: two use cases in the same classifications, each building with its address.
        var writer = new GremlinInstanceRepository(g, writeContext, ArcadeDbDatabaseFixture.Http);
        var kept = Stage(writer, TestUseCases.A, 300);
        var deleted = Stage(writer, TestUseCases.B, 3000);
        await writer.FlushStaged(Ct);
        var reader = new GremlinInstanceRepository(g, readContext, ArcadeDbDatabaseFixture.Http);

        // The reader's own database holds the use case it reads.
        foreach (var id in kept)
        {
            readContext.InstanceMetadata.Add(new InstanceMetaData { Id = id, Name = id });
            readContext.InstanceMemberships.Add(new InstanceMembership { InstanceId = id, UseCaseId = TestUseCases.A });
        }

        await readContext.SaveChangesAsync(Ct);

        // Act: read the graph over and over while the other use case is deleted in steps.
        using var done = new CancellationTokenSource();
        var reads = Task.Run(async () =>
        {
            var count = 0;
            while (!done.IsCancellationRequested)
            {
                var graph = await reader.GetGraph(TestUseCases.A, [Building, Address], Ct);
                graph.Instances.Select(i => i.Id).ShouldBeSubsetOf(kept.Concat(deleted));
                count++;
            }

            return count;
        }, Ct);

        foreach (var chunk in deleted.Chunk(100))
        {
            foreach (var id in chunk)
                writer.StageDeleteInstance(id);
            await writer.FlushStaged(Ct);
        }

        await done.CancelAsync();
        var readCount = await reads;

        // Assert
        readCount.ShouldBeGreaterThan(0);
        var after = await reader.GetGraph(TestUseCases.A, [Building, Address], Ct);
        after.Instances.Select(i => i.Id).ShouldBe(kept, ignoreOrder: true);
        after.Relations.Count.ShouldBe(kept.Count / 2);
    }

    /// <summary>Stages pairs of a building and its address, and returns their IDs.</summary>
    private static List<string> Stage(GremlinInstanceRepository repository, Guid useCase, int count)
    {
        var ids = new List<string>();
        for (var i = 0; i < count / 2; i++)
        {
            var building = Guid.NewGuid().ToString();
            var address = Guid.NewGuid().ToString();
            repository.StageNode(null, building, Building, useCase, "Building", new Dictionary<string, string?>());
            repository.StageNode(null, address, Address, useCase, "Address", new Dictionary<string, string?>());
            repository.StageRelation(building, address, HasAddress);
            ids.Add(building);
            ids.Add(address);
        }

        return ids;
    }
}
