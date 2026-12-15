// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Shouldly;
using Gaeco.Instance.Infrastructure.Exceptions;
using Gaeco.Instance.Infrastructure.Repositories;
using Gaeco.Instance.Infrastructure.Tests.TestUtils.Collection;
using Gaeco.Instance.Infrastructure.Tests.TestUtils.Fixtures;
using Gaeco.Instance.Domain.Models;
using Gremlin.Net.Process.Traversal;
using Microsoft.EntityFrameworkCore;
using NSubstitute;

namespace Gaeco.Instance.Infrastructure.Tests.Repositories.InstanceRepositoryTests;

[Collection(nameof(DatabaseTestCollection))]
[Trait("Category", "Integration")]
public class CreateInstance
{
    private readonly GraphTraversalSource g;
    private readonly InstanceServiceDbContext dbContext;
    private readonly DbContextOptions<InstanceServiceDbContext> dbContextOptions;

    private readonly GremlinInstanceRepository instanceRepository;

    public CreateInstance(ArcadeDbDatabaseFixture graphFixture, DbContextFixture dbContextFixture)
    {
        g = graphFixture.TraversalSource;

        dbContextOptions = dbContextFixture.DbContextOptions;
        dbContext = dbContextFixture.DbContext;

        instanceRepository = new GremlinInstanceRepository(g, dbContext, ArcadeDbDatabaseFixture.Http);
    }

    [Fact]
    public async Task When_CorrectInput_Then_BothDatabaseCorrectlyFilled()
    {
        // Arrange
        var name = "TestInstance";
        var classificationId = "TestClassification";
        var data = new Dictionary<string, string>
        {
            { "key1", "value1" },
            { "key2", "value2" },
        };

        // Act
        var id = await instanceRepository.CreateInstance(name, classificationId, data);

        // Assert
        id.ShouldNotBeNull();

        var vertices = await g.V().Has("Instance", "Id", id)
            .ElementMap<object>()
            .Promise(t => t.ToList(), TestContext.Current.CancellationToken);

        var vertex = vertices.ShouldHaveSingleItem();
        vertex["Name"]?.ToString().ShouldBe(name);
        vertex["ClassificationId"]?.ToString().ShouldBe(classificationId);

        var instance = dbContext.InstanceMetadata.FirstOrDefault(i => i.Id == id);
        instance.ShouldNotBeNull();
        instance!.Name.ShouldBe(name);
        instance!.ClassificationId.ShouldBe(classificationId);
        instance!.Properties.ShouldBe(data, ignoreOrder: true);
    }

    [Fact]
    public async Task When_PostgresHasError_Then_DatabaseException()
    {
        // Arrange
        var name = "TestInstance";
        var classificationId = "TestClassification";
        var data = new Dictionary<string, string>
        {
            { "key1", "value1" },
            { "key2", "value2" },
        };

        var dbContext = Substitute.For<InstanceServiceDbContext>(dbContextOptions);
        dbContext.Add(Arg.Any<InstanceMetaData>()).Returns(x => throw new Exception());

        var instanceRepository = new GremlinInstanceRepository(g, dbContext, ArcadeDbDatabaseFixture.Http);

        // Act
        Func<Task> act = async () => await instanceRepository.CreateInstance(name, classificationId, data);

        // Assert
        await act.ShouldThrowAsync<DatabaseException>();
    }
}
