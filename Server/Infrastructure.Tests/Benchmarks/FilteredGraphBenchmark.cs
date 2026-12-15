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
using System.Linq.Dynamic.Core;
using Gaeco.Instance.Api.Services;
using Gaeco.Instance.Api.Utilities;
using Gaeco.Instance.Api.Utilities.Provider;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Enums;
using Gaeco.Instance.Infrastructure.Repositories;
using Gaeco.Instance.Infrastructure.Tests.TestUtils;
using Gaeco.Instance.Infrastructure.Tests.TestUtils.Collection;
using Gaeco.Instance.Infrastructure.Tests.TestUtils.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace Gaeco.Instance.Infrastructure.Tests.Benchmarks;

using Instance = Gaeco.Instance.Domain.Models.Instance;

/// <summary>
/// Times the filtered graph against ArcadeDB and PostgreSQL in containers, next to the whole graph
/// and to the former filter (every instance and its values read, the query applied in memory), and
/// checks that both filters give the same graph. Explicit: it takes minutes.
/// </summary>
/// <remarks>
/// A building model: storeys containing elements, walls with openings filled by windows and doors,
/// spaces, every element with a few values. <c>FILTER_BENCH_ELEMENTS</c> sets the number of elements
/// (20,000 by default).
/// </remarks>
[Collection(nameof(DatabaseTestCollection))]
[Trait("Category", "Benchmark")]
public class FilteredGraphBenchmark(
    ArcadeDbDatabaseFixture graph, PostgresDatabaseFixture database, ITestOutputHelper output) : IClassFixture<PostgresDatabaseFixture>
{
    private static readonly Guid UseCase = Guid.Parse("9951aaaa-0000-4000-8000-000000000001");
    private const string Group = "9951bbbb-0000-4000-8000-000000000001";
    private const string Ifc = "https://identifier.buildingsmart.org/uri/buildingsmart/ifc/4.3/class/";
    private const string ContainsElement = "https://gaeco.ekkodale.com/ontology/containsElement";
    private const string HasFilling = "https://gaeco.ekkodale.com/ontology/hasFillingElement";
    private const string Aggregates = "https://gaeco.ekkodale.com/ontology/aggregates";
    private const string FloorHasSpace = "https://ibpdi.org/ontology/2.0/floorHasSpace";

    private static readonly string[] Elements = ["IfcWall", "IfcFurniture", "IfcColumn", "IfcBeam", "IfcSlab", "IfcRailing", "IfcMember", "IfcStair"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    public async Task Measure_TheFilteredGraphAgainstTheFormerFilter()
    {
        var elements = int.TryParse(Environment.GetEnvironmentVariable("FILTER_BENCH_ELEMENTS"), out var size) ? size : 20_000;
        var g = graph.TraversalSource;
        await using (var context = Context())
        {
            await context.InstanceMetadata.ExecuteDeleteAsync(Ct);
            await context.InstanceMemberships.ExecuteDeleteAsync(Ct);
            await context.RelationMemberships.ExecuteDeleteAsync(Ct);
        }

        var classes = await Seed(elements);

        var rights = Substitute.For<IAccessRightsProvider>();
        var accessibilities = classes.ToDictionary(c => c, _ => Accessibility.FullControl);
        rights.GetUseCaseAccessibilitiesAsync(UseCase, Arg.Any<CancellationToken>()).Returns(accessibilities);
        rights.GetAccessibilitiesAsync(UseCase, Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>()).Returns(accessibilities);
        var groups = Substitute.For<IUserGroupProvider>();
        groups.GetUserGroupIdsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns([Group]);
        var ontology = Substitute.For<IOntologyProvider>();
        ontology.GetRelationLabelsAsync(Arg.Any<CancellationToken>()).Returns(new Dictionary<string, string>());

        var queries = new Dictionary<string, string>
        {
            ["narrow predicate"] = Q("r.Label CONTAINS 'floorHasSpace'"),
            ["wide predicate"] = Q("r.Label CONTAINS 'containsElement'"),
            ["subject classification"] = Q($"a.ClassificationId = '{Ifc}IfcBuildingStorey'"),
            ["predicate and object classification"] = Q($"r.Label CONTAINS 'hasFillingElement' AND b.ClassificationId = '{Ifc}IfcWindow'", "a, b"),
            ["object name"] = Q("b.Name CONTAINS 'Wall 12'"),
            ["object value"] = Q($"b.ClassificationId = '{Ifc}IfcWall' AND b.Properties.urn:p:material = 'Brick 8'"),
            ["across ends (whole graph)"] = Q("a.Name CONTAINS 'Storey 1' OR b.Name CONTAINS 'Storey 1'"),
        };

        output.WriteLine($"{elements:N0} elements, {classes.Count} classifications");
        await using (var context = Context())
        {
            var service = Service(new GremlinInstanceRepository(g, context, ArcadeDbDatabaseFixture.Http), rights, groups, ontology);
            var whole = await Median(() => service.GetGraphAsync(UseCase, Ct));
            output.WriteLine($"whole graph: {whole.Milliseconds} ms, {whole.Result.Instances.Count()} instances");
        }

        foreach (var (name, query) in queries)
        {
            await using var context = Context();
            var repository = new GremlinInstanceRepository(g, context, ArcadeDbDatabaseFixture.Http);
            var service = Service(repository, rights, groups, ontology);

            var former = await Median(() => FormerFilter(repository, query, accessibilities));
            var now = await Median(() => service.GetFilteredGraphAsync(UseCase, query, "token", Ct));

            var (nowInstances, nowRelations) = Shape(now.Result);
            var (formerInstances, formerRelations) = Shape(former.Result);
            nowInstances.ShouldBe(formerInstances, customMessage: name);
            nowRelations.ShouldBe(formerRelations, customMessage: name);
            output.WriteLine($"{name}: former {former.Milliseconds} ms, now {now.Milliseconds} ms, {now.Result.Instances.Count()} instances, {now.Result.Relations.Count()} relations");
        }
    }

    /// <summary>
    /// A context with pooled connections to 127.0.0.1: on Windows, localhost tries IPv6 first and
    /// each new connection then waits about two seconds.
    /// </summary>
    private InstanceServiceDbContext Context() => PostgresDatabaseFixture.CreateContext(
        new Npgsql.NpgsqlConnectionStringBuilder(database.ConnectionString) { Host = "127.0.0.1", Pooling = true }.ConnectionString);

    private static GraphService Service(GremlinInstanceRepository repository, IAccessRightsProvider rights, IUserGroupProvider groups, IOntologyProvider ontology) =>
        new(NullLogger<GraphService>.Instance, repository, rights, groups, new CypherToLinqTranslator(), ontology);

    private static string Q(string where, string returns = "a, r, b") => $"MATCH (a)-[r]->(b)\nWHERE {where}\nRETURN {returns}";

    /// <summary>The median time of five runs after a first one, and the result of the last.</summary>
    private static async Task<(long Milliseconds, T Result)> Median<T>(Func<Task<T>> run)
    {
        var result = await run();
        var times = new List<long>();
        for (var i = 0; i < 5; i++)
        {
            var watch = Stopwatch.StartNew();
            result = await run();
            times.Add(watch.ElapsedMilliseconds);
        }

        return (times.Order().ElementAt(2), result);
    }

    /// <summary>A graph compared regardless of order; an end that is no instance as <c>?</c>.</summary>
    private static (List<string> Instances, List<string> Relations) Shape(GraphResult result)
    {
        var ids = result.Instances.Select(entry => entry.instance.Id).ToHashSet();
        string End(string id) => ids.Contains(id) ? id : "?";
        return (
            result.Instances.Select(entry => $"{entry.instance.Id} {entry.instance.Name} {entry.accessibility}").Order().ToList(),
            result.Relations.Select(relation => $"{End(relation.SubjectId)} {relation.PredicateUri} {End(relation.ObjectId)}").Order().ToList());
    }

    /// <summary>The former filter: every instance and its values read, the query applied to every relation in memory.</summary>
    private static async Task<GraphResult> FormerFilter(
        GremlinInstanceRepository repository, string query, IReadOnlyDictionary<string, Accessibility> accessibilities)
    {
        var translation = new CypherToLinqTranslator().InterpreteCypher(query, new CypherToLinqTranslator.RelationVariableNames
        {
            Subject = nameof(FormerRelation.SubjectInstance),
            Predicate = nameof(FormerRelation.Predicate),
            Object = nameof(FormerRelation.ObjectInstance),
        });

        var instances = (await repository.GetInstances(UseCase, accessibilities.Keys.ToList(), ct: Ct)).ToList();
        var ids = instances.Select(instance => instance.Id).ToHashSet();
        var relations = instances.SelectMany(instance => instance.Relations).Distinct()
            .Where(relation => ids.Contains(relation.SubjectId) || ids.Contains(relation.ObjectId))
            .ToList();
        var values = await repository.GetMetadata(instances.Select(instance => instance.Id).ToList(), Ct);
        foreach (var instance in instances)
            instance.Properties = values.TryGetValue(instance.Id, out var metadata) ? metadata.Properties : [];

        var byId = instances.ToDictionary(instance => instance.Id);
        var matching = relations
            .Select(relation => new FormerRelation
            {
                SubjectInstance = byId.GetValueOrDefault(relation.SubjectId) ?? new Instance(),
                Predicate = new FormerPredicate { Label = relation.PredicateUri },
                ObjectInstance = byId.GetValueOrDefault(relation.ObjectId) ?? new Instance(),
            })
            .AsQueryable()
            .Where(translation.LinqWhere)
            .ToList();

        var shown = matching
            .SelectMany(relation => new[]
            {
                translation.ReturnContainsSubject ? relation.SubjectInstance : new Instance(),
                translation.ReturnContainsObject ? relation.ObjectInstance : new Instance(),
            })
            .Where(instance => !string.IsNullOrEmpty(instance.ClassificationId))
            .DistinctBy(instance => instance.Id)
            .Select(instance => (instance, accessibilities.GetValueOrDefault(instance.ClassificationId, Accessibility.None)))
            .ToList();

        return new GraphResult
        {
            Instances = shown,
            Relations = translation.ReturnContainsPredicate
                ? matching.Select(relation => new InstanceRelation
                {
                    SubjectId = translation.ReturnContainsSubject ? relation.SubjectInstance.Id : string.Empty,
                    PredicateUri = relation.Predicate.Label,
                    ObjectId = translation.ReturnContainsObject ? relation.ObjectInstance.Id : string.Empty,
                }).ToList()
                : [],
        };
    }

    /// <summary>
    /// A building with storeys, each containing elements; walls with openings, filled by windows
    /// and doors; floors with spaces. Returns the classifications.
    /// </summary>
    private async Task<List<string>> Seed(int elements)
    {
        var watch = Stopwatch.StartNew();
        await using var context = Context();
        var repository = new GremlinInstanceRepository(graph.TraversalSource, context, ArcadeDbDatabaseFixture.Http);
        var classes = new HashSet<string>();
        var count = 0;

        string Node(string classification, string name, Dictionary<string, string?> values)
        {
            var id = Guid.NewGuid().ToString();
            classes.Add(classification);
            repository.StageNode(null, id, classification, UseCase, name, values);
            count++;
            return id;
        }

        var building = Node($"{Ifc}IfcBuilding", "Building", new() { ["urn:p:height"] = "30" });
        var storeys = Enumerable.Range(0, 10).Select(s => Node($"{Ifc}IfcBuildingStorey", $"Storey {s}", new() { ["urn:p:elevation"] = $"{s * 3}" })).ToList();
        foreach (var storey in storeys)
            repository.StageRelation(UseCase, building, storey, Aggregates);

        for (var f = 0; f < 10; f++)
        {
            var floor = Node("https://ibpdi.org/ontology/2.0/Floor", $"Floor {f}", []);
            for (var s = 0; s < 3; s++)
            {
                var space = Node("https://ibpdi.org/ontology/2.0/Space", $"Space {f}.{s}", new() { ["urn:p:type"] = s == 0 ? "Office" : "Lab" });
                repository.StageRelation(UseCase, floor, space, FloorHasSpace);
            }
        }

        for (var e = 0; e < elements; e++)
        {
            var kind = Elements[e % Elements.Length];
            var element = Node($"{Ifc}{kind}", $"{kind[3..]} {e}", new() { ["urn:p:material"] = $"Brick {e % 50}", ["urn:p:fireRating"] = $"F{e % 4 * 30}", ["urn:p:guid"] = $"{e:x8}" });
            repository.StageRelation(UseCase, storeys[e % storeys.Count], element, ContainsElement);
            if (kind == "IfcWall" && e % 3 == 0)
            {
                var opening = Node($"{Ifc}IfcOpeningElement", $"Opening {e}", []);
                var filling = Node($"{Ifc}{(e % 2 == 0 ? "IfcWindow" : "IfcDoor")}", $"Filling {e}", new() { ["urn:p:width"] = "90" });
                repository.StageRelation(UseCase, element, opening, HasFilling);
                repository.StageRelation(UseCase, opening, filling, HasFilling);
                repository.StageRelation(UseCase, storeys[e % storeys.Count], filling, ContainsElement);
            }

            if (e % 1_000 == 999)
                await repository.FlushStaged(Ct);
        }

        await repository.FlushStaged(Ct);
        output.WriteLine($"seeded {count:N0} instances in {watch.Elapsed.TotalSeconds:N0} s");
        return classes.ToList();
    }

    /// <summary>A relation as the former filter saw it.</summary>
    private sealed class FormerRelation
    {
        public Instance SubjectInstance { get; set; } = new();

        public FormerPredicate Predicate { get; set; } = new();

        public Instance ObjectInstance { get; set; } = new();
    }

    /// <summary>The predicate of a <see cref="FormerRelation"/>.</summary>
    private sealed class FormerPredicate
    {
        public string Label { get; set; } = string.Empty;
    }
}
