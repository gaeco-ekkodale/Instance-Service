// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Diagnostics;
using Gremlin.Net.Process.Traversal;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Graph;
using Gaeco.Instance.Infrastructure.Repositories;
using Gaeco.Instance.Infrastructure.Tests.TestUtils;
using Gaeco.Instance.Infrastructure.Tests.TestUtils.Collection;
using Gaeco.Instance.Infrastructure.Tests.TestUtils.Fixtures;
using Shouldly;

namespace Gaeco.Instance.Infrastructure.Tests.Repositories.InstanceRepositoryTests;

/// <summary>
/// The relations a filtered graph is read from are those the whole graph hands its instances,
/// narrowed by predicate and by conditions on subject and object, resolved in PostgreSQL.
/// </summary>
[Collection(nameof(DatabaseTestCollection))]
[Trait("Category", "Integration")]
public class RelationCandidates : IAsyncLifetime
{
    private static readonly Guid UseCase = Guid.Parse("0e5ac0de-0000-4000-8000-000000000001");
    private static readonly Guid OtherUseCase = Guid.Parse("0e5ac0de-0000-4000-8000-000000000002");

    private readonly GraphTraversalSource g;
    private string connectionString = string.Empty;
    private InstanceServiceDbContext dbContext = null!;
    private GremlinInstanceRepository repository = null!;

    // Unique per test, so the shared database's other content does not count.
    private readonly string building = $"Building-{Guid.NewGuid()}";
    private readonly string floor = $"Floor-{Guid.NewGuid()}";
    private readonly string space = $"Space-{Guid.NewGuid()}";
    private readonly string sensor = $"Sensor-{Guid.NewGuid()}";
    private readonly string hasFloor = $"urn:hasFloor-{Guid.NewGuid()}";
    private readonly string hasSpace = $"urn:hasSpace-{Guid.NewGuid()}";
    private readonly string isAbout = $"urn:isAbout-{Guid.NewGuid()}";
    private readonly string adjacent = $"urn:adjacent-{Guid.NewGuid()}";

    private string[] Read => [building, floor, space];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public RelationCandidates(ArcadeDbDatabaseFixture graphFixture)
    {
        g = graphFixture.TraversalSource;
    }

    public async ValueTask InitializeAsync()
    {
        connectionString = await PostgresDatabaseFixture.CreateDatabaseAsync();
        dbContext = PostgresDatabaseFixture.CreateContext(connectionString);
        repository = new GremlinInstanceRepository(g, dbContext, ArcadeDbDatabaseFixture.Http);
    }

    public async ValueTask DisposeAsync()
    {
        await dbContext.DisposeAsync();
        await PostgresDatabaseFixture.DropDatabaseAsync(connectionString);
    }

    [Fact]
    public async Task When_Narrowed_Then_TheCandidatesAreTheRelationsOfTheWholeGraphThatMeetTheQuery()
    {
        // Arrange
        await Building();
        var spaceOnly = new HashSet<string>(StringComparer.Ordinal) { space };
        var all = new HashSet<string>(StringComparer.Ordinal) { building, floor, space };
        var queries = new Dictionary<string, RelationCandidateQuery>
        {
            ["predicate"] = new() { Predicates = [hasSpace] },
            ["predicates, one of no edge"] = new() { Predicates = [hasFloor, isAbout, "urn:none"] },
            ["object value"] = new()
            {
                Object = new AllOf([new FieldCondition(InstanceField.ClassificationId, null, TextComparison.Is, space), new FieldCondition(InstanceField.Property, "type", TextComparison.Is, "Office")]),
                ReadableClassifications = all,
            },
            ["subject name and predicate"] = new() { Predicates = [hasSpace], Subject = new FieldCondition(InstanceField.Name, null, TextComparison.Contains, "Floor 1") },
            ["subject not a value"] = new() { Subject = new NoneOf(new FieldCondition(InstanceField.Property, "area", TextComparison.Is, "20")), ReadableClassifications = spaceOnly },
            ["both ends"] = new()
            {
                Subject = new AnyOf([new FieldCondition(InstanceField.Id, null, TextComparison.Is, "s-1"), new FieldCondition(InstanceField.Name, null, TextComparison.Contains, "Floor")]),
                Object = new FieldCondition(InstanceField.Property, "type", TextComparison.Contains, "Lab"),
                ReadableClassifications = all,
            },
            ["value of an unreadable classification"] = new() { Object = new FieldCondition(InstanceField.Property, "type", TextComparison.Is, "Office"), ReadableClassifications = new HashSet<string> { building } },
        };

        // Act and assert
        foreach (var (name, query) in queries)
        {
            var expected = await Expected(query);
            var actual = await repository.GetRelationCandidates(UseCase, Read, query, Ct);

            Relations(actual).ShouldBe(expected.Relations, customMessage: name);
            actual.Instances.Select(instance => $"{instance.Id} {instance.Name} {instance.ClassificationId} {instance.Version}").Order().ToList()
                .ShouldBe(expected.Instances, customMessage: name);
        }

        (await repository.GetPredicates(Ct)).ShouldContain(hasSpace);
    }

    [Fact]
    public async Task When_ManyInstancesMeetTheCondition_Then_TheirClassificationsAreReadInstead_WithTheSameCandidates()
    {
        // Arrange: more spaces than are looked up one by one.
        var floorId = Node(floor, "Floor 0", []);
        for (var s = 0; s < 2_100; s++)
        {
            var id = Node(space, $"Space {s}", new() { ["type"] = s % 3 == 0 ? "Office" : "Lab" });
            repository.StageRelation(UseCase, floorId, id, hasSpace);
        }
        await repository.FlushStaged(Ct);

        var query = new RelationCandidateQuery
        {
            Object = new FieldCondition(InstanceField.Property, "type", TextComparison.Is, "Lab"),
            ReadableClassifications = new HashSet<string> { space },
        };

        // Act
        var whole = Stopwatch.StartNew();
        var expected = await Expected(query);
        whole.Stop();
        var narrowed = Stopwatch.StartNew();
        var actual = await repository.GetRelationCandidates(UseCase, Read, query, Ct);
        narrowed.Stop();

        // Assert
        Relations(actual).ShouldBe(expected.Relations);
        actual.Relations.Count.ShouldBe(1_400);
        TestContext.Current.SendDiagnosticMessage($"Whole graph with values {whole.ElapsedMilliseconds} ms, candidates {narrowed.ElapsedMilliseconds} ms");
    }

    /// <summary>
    /// What the query asks for, worked out from the whole graph as the filtered graph read it before:
    /// every instance with its relations, the values from the metadata.
    /// </summary>
    private async Task<(List<string> Relations, List<string> Instances)> Expected(RelationCandidateQuery query)
    {
        var instances = (await repository.GetInstances(UseCase, Read, ct: Ct)).ToDictionary(instance => instance.Id);
        var values = await repository.GetMetadata(instances.Keys.ToList(), Ct);

        bool Meets(string id, InstanceCondition? condition) =>
            condition is null || (instances.ContainsKey(id) && condition.Holds(values[id], query.ReadableClassifications));

        var relations = instances.Values.SelectMany(instance => instance.Relations).Distinct()
            .Where(relation => instances.ContainsKey(relation.SubjectId) || instances.ContainsKey(relation.ObjectId))
            .Where(relation => query.Predicates is null || query.Predicates.Contains(relation.PredicateUri))
            .Where(relation => Meets(relation.SubjectId, query.Subject) && Meets(relation.ObjectId, query.Object))
            .ToList();

        var ends = relations.SelectMany(relation => new[] { relation.SubjectId, relation.ObjectId })
            .Where(instances.ContainsKey)
            .Distinct()
            .Select(id => instances[id])
            .Select(instance => $"{instance.Id} {instance.Name} {instance.ClassificationId} {instance.Version}")
            .Order()
            .ToList();

        return (Relations(new GraphPart([], relations)), ends);
    }

    private static List<string> Relations(GraphPart part) =>
        part.Relations.Select(relation => $"{relation.SubjectId} {relation.PredicateUri} {relation.ObjectId}").Order().ToList();

    /// <summary>
    /// A building with floors and spaces with values, spaces next to each other and to themselves,
    /// sensors of a classification not read, an archived space and a space only another use case holds.
    /// </summary>
    private async Task Building()
    {
        var b = Node(building, "Building 0", new() { ["height"] = "12" }, id: "b-0");
        for (var f = 0; f < 3; f++)
        {
            var floorId = Node(floor, $"Floor {f}", [], id: $"f-{f}");
            repository.StageRelation(UseCase, b, floorId, hasFloor);
            for (var s = 0; s < 4; s++)
            {
                var n = f * 4 + s;
                var values = new Dictionary<string, string?> { ["type"] = n % 3 == 0 ? "Office" : "Lab", ["area"] = n % 4 == 0 ? null : $"{10 + n * 5}" };
                var spaceId = Node(space, $"Space {n}", values, id: $"s-{n}");
                repository.StageRelation(UseCase, floorId, spaceId, hasSpace);
            }
        }

        repository.StageRelation(UseCase, "s-1", "s-1", adjacent);
        repository.StageRelation(UseCase, "s-1", "s-2", adjacent);
        for (var x = 0; x < 2; x++)
        {
            Node(sensor, $"Sensor {x}", new() { ["unit"] = "C" }, id: $"x-{x}");
            repository.StageRelation(UseCase, $"x-{x}", $"s-{x * 3}", isAbout);
        }

        // Archived, and held only by another use case: their edges are no candidates.
        Node(space, "Space archived", new() { ["type"] = "Office" }, id: "s-archived", status: InstanceStatus.Archived);
        repository.StageRelation(UseCase, "f-0", "s-archived", hasSpace);
        repository.StageMembership(OtherUseCase, "s-foreign", holds: true);
        repository.StageNode(null, new InstanceMetaData { Id = "s-foreign", Name = "Space foreign", ClassificationId = space, Properties = new() { ["type"] = "Office" } });
        repository.StageRelation("f-0", "s-foreign", hasSpace);

        await repository.FlushStaged(Ct);
    }

    private string Node(string classificationId, string name, Dictionary<string, string?> values, string? id = null, string status = InstanceStatus.Active)
    {
        id ??= Guid.NewGuid().ToString();
        repository.StageNode(null, id, classificationId, UseCase, name, values, status: status);
        return id;
    }
}
