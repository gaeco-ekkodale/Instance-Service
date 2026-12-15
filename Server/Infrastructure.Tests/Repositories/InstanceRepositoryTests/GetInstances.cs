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
using Gaeco.Instance.Infrastructure.Repositories;
using Gaeco.Instance.Infrastructure.Tests.TestUtils;
using Gaeco.Instance.Infrastructure.Tests.TestUtils.Collection;
using Gaeco.Instance.Infrastructure.Tests.TestUtils.Fixtures;
using Gaeco.Instance.Domain.Models;
using Gremlin.Net.Process.Traversal;

namespace Gaeco.Instance.Infrastructure.Tests.Repositories.InstanceRepositoryTests;

[Collection(nameof(DatabaseTestCollection))]
[Trait("Category", "Integration")]
public class GetInstances
{
    private readonly GraphTraversalSource g;
    private readonly InstanceServiceDbContext dbContext;

    private readonly GremlinInstanceRepository instanceRepository;

    private static readonly Guid UseCase = Guid.Parse("0e5ac0de-0000-4000-8000-000000000001");

    public GetInstances(ArcadeDbDatabaseFixture graphFixture, DbContextFixture dbContextFixture)
    {
        g = graphFixture.TraversalSource;
        dbContext = dbContextFixture.DbContext;

        instanceRepository = new GremlinInstanceRepository(g, dbContext, ArcadeDbDatabaseFixture.Http);
    }

    [Fact]
    public async Task When_NoInstances_Then_ReturnEmpty()
    {
        // Act
        var instances = await instanceRepository.GetInstances();

        // Assert
        instances.ShouldBeEmpty();
    }

    [Fact]
    public async Task When_WithOutMetadata_Then_SimpleInformationRetrieved()
    {
        // Arrange
        await instanceRepository.CreateInstance("name", "classification", new Dictionary<string, string> { { "key1", "value1" } });
        await instanceRepository.CreateInstance("name2", "classification2", new Dictionary<string, string> { { "key1", "value1" } });
        await instanceRepository.CreateInstance("name2", "classification2", new Dictionary<string, string> { { "key1", "value1" } });

        // Act
        var instances = await instanceRepository.GetInstances();

        // Assert
        instances.Count().ShouldBe(3);
        instances.ShouldAllBe(instance => instance.Properties.Count == 0);
    }

    [Fact]
    public async Task When_InstancesAreRelated_Then_EachCarriesTheRelationsItIsSubjectOrObjectOf_EachOnce()
    {
        // Arrange
        var building = await instanceRepository.CreateInstance("building", "classification", []);
        var address = await instanceRepository.CreateInstance("address", "classification", []);
        var loner = await instanceRepository.CreateInstance("loner", "classification", []);
        await instanceRepository.CreateRelations(
            new InstanceRelation { SubjectId = building, ObjectId = address, PredicateUri = "hasAddress" },
            new InstanceRelation { SubjectId = building, ObjectId = building, PredicateUri = "isPartOf" });

        // Act
        var instances = (await instanceRepository.GetInstances()).ToDictionary(instance => instance.Id);

        // Assert
        instances[building].Relations.Select(r => (r.SubjectId, r.PredicateUri, r.ObjectId))
            .ShouldBe([(building, "hasAddress", address), (building, "isPartOf", building)], ignoreOrder: true);
        instances[address].Relations.Select(r => (r.SubjectId, r.PredicateUri, r.ObjectId))
            .ShouldBe([(building, "hasAddress", address)]);
        instances[loner].Relations.ShouldBeEmpty();
    }

    [Fact]
    public async Task When_ReadByClassification_Then_OnlyTheirInstancesComeWithEveryRelationTouchingThem()
    {
        // Arrange: a building and its address are asked for, a site and a lone floor are not.
        var building = await instanceRepository.CreateInstance(UseCase, "building", "Building", []);
        var address = await instanceRepository.CreateInstance(UseCase, "address", "Address", []);
        var site = await instanceRepository.CreateInstance(UseCase, "site", "Site", []);
        var floor = await instanceRepository.CreateInstance(UseCase, "floor", "Floor", []);
        await instanceRepository.CreateInstance(TestUseCases.Other, "elsewhere", "Building", []);
        await instanceRepository.CreateRelations(
            new InstanceRelation { SubjectId = building, ObjectId = address, PredicateUri = "hasAddress" },
            new InstanceRelation { SubjectId = site, ObjectId = building, PredicateUri = "hasBuilding" },
            new InstanceRelation { SubjectId = address, ObjectId = floor, PredicateUri = "nearby" },
            new InstanceRelation { SubjectId = site, ObjectId = floor, PredicateUri = "hasFloor" });

        // Act
        var instances = (await instanceRepository.GetInstances(UseCase, ["Building", "Address"])).ToDictionary(instance => instance.Id);

        // Assert
        instances.Keys.ShouldBe([building, address], ignoreOrder: true);
        instances[building].Relations.Select(r => (r.SubjectId, r.PredicateUri, r.ObjectId))
            .ShouldBe([(building, "hasAddress", address), (site, "hasBuilding", building)], ignoreOrder: true);
        instances[address].Relations.Select(r => (r.SubjectId, r.PredicateUri, r.ObjectId))
            .ShouldBe([(building, "hasAddress", address), (address, "nearby", floor)], ignoreOrder: true);
    }

    [Fact]
    public async Task When_ReadByNoClassification_Then_NothingIsRead()
    {
        // Arrange
        await instanceRepository.CreateInstance("building", "Building", []);

        // Act
        var instances = await instanceRepository.GetInstances(UseCase, Array.Empty<string>());

        // Assert
        instances.ShouldBeEmpty();
    }

    [Fact]
    public async Task When_WithMetadata_Then_ThePropertiesAreFilledIn()
    {
        // Arrange
        var first = await instanceRepository.CreateInstance("first", "classification", new Dictionary<string, string> { ["code"] = "1" });
        var second = await instanceRepository.CreateInstance("second", "classification", new Dictionary<string, string> { ["code"] = "2" });

        // Act
        var instances = (await instanceRepository.GetInstances(withMetadata: true)).ToDictionary(instance => instance.Id);

        // Assert
        instances[first].Properties.ShouldBe(new Dictionary<string, string> { ["code"] = "1" });
        instances[second].Properties.ShouldBe(new Dictionary<string, string> { ["code"] = "2" });
    }
}
