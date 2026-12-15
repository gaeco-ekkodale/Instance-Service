// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Linq.Dynamic.Core;
using Gaeco.Instance.Api.Services;
using Gaeco.Instance.Api.Tests.TestData;
using Gaeco.Instance.Api.Utilities;
using Gaeco.Instance.Api.Utilities.Provider;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Enums;
using Gaeco.Instance.Domain.Repositories;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace Gaeco.Instance.Api.Tests.Services;

using Instance = Gaeco.Instance.Domain.Models.Instance;

/// <summary>
/// The filtered graph narrows what it reads by the parts of the query it can resolve in the
/// database, and gives the same instances and relations as reading the whole graph and filtering it
/// in memory did. The reference below is that former filter, kept here only to compare with.
/// </summary>
public sealed class FilteredGraphEquivalenceTests
{
    private static readonly Guid UseCaseId = Guid.Parse("3fa85f64-5717-4562-b3fc-2c963f66afa6");
    private const string Token = "token";

    private const string Building = "urn:class:Building";
    private const string Floor = "urn:class:Floor";
    private const string Space = "urn:class:Space";
    private const string Address = "urn:class:Address";
    private const string Wall = "urn:class:Wall";
    // Held by the use case, but without a right in it: an end of a relation that is no instance read.
    private const string Sensor = "urn:class:Sensor";

    private const string HasAddress = "urn:rel:hasAddress";
    private const string HasFloor = "urn:rel:buildingHasFloor";
    private const string HasSpace = "urn:rel:floorHasSpace";
    private const string HasWall = "urn:rel:spaceHasWall";
    private const string IsAbout = "urn:rel:isAbout";
    private const string Adjacent = "urn:rel:adjacentTo";

    /// <summary>The callers: one reading every classification, one reading some, one reading none.</summary>
    private static readonly Dictionary<string, string[]> Callers = new()
    {
        ["reads all"] = [Building, Floor, Space, Address, Wall],
        ["reads building and space"] = [Building, Space],
        ["reads none"] = [],
    };

    /// <summary>The queries, and whether they narrow what is read.</summary>
    private static readonly Dictionary<string, (string Query, bool Narrows)> Queries = new()
    {
        ["predicate contains"] = (Q("r.Label CONTAINS 'Space'"), true),
        ["predicate is"] = (Q($"r.Label = '{HasWall}'"), true),
        ["predicate is not"] = (Q($"NOT r.Label = '{HasWall}'"), false),
        ["subject classification"] = (Q($"a.ClassificationId = '{Building}'"), true),
        ["object classification and predicate"] = (Q($"r.Label CONTAINS 'Has' AND b.ClassificationId = '{Space}'", "a, b"), true),
        ["subject name contains"] = (Q("a.Name CONTAINS 'Floor 1'"), true),
        ["subject name or"] = (Q("a.Name = 'Space 3' OR a.Name = 'Space 4'"), true),
        ["subject id"] = (Q("a.Id = 'space-2'"), true),
        ["object of a classification without right"] = (Q($"b.ClassificationId = '{Sensor}'"), true),
        ["subject without right"] = (Q($"r.Label = '{IsAbout}'"), true),
        ["object value"] = (Q($"r.Label = '{HasSpace}' AND b.Properties.urn:p:type = 'Office'"), true),
        ["subject value after classification"] = (Q($"a.ClassificationId = '{Space}' AND a.Properties.urn:p:type CONTAINS 'ff'"), true),
        ["value or name"] = (Q($"b.ClassificationId = '{Space}' AND (b.Name CONTAINS 'Space 1' OR b.Properties.urn:p:type = 'Office')"), true),
        ["value missing somewhere"] = (Q($"a.ClassificationId = '{Space}' AND a.Properties.urn:p:area = '20'"), true),
        ["backward, object only"] = (Q2($"r.Label = '{HasAddress}'", "a"), true),
        ["backward, subject only"] = (Q2($"r.Label = '{HasSpace}' AND a.Name CONTAINS '1'", "b"), true),
        ["self relation"] = (Q($"r.Label = '{Adjacent}'"), true),
        ["predicate only returned"] = (Q($"r.Label CONTAINS 'Wall'", "r"), true),
        ["no match"] = (Q("a.Name = 'nobody'"), true),
        ["placeholder could match"] = (Q($"NOT a.ClassificationId = '{Building}'"), false),
        ["empty name"] = (Q("a.Name = ''"), false),
        ["starts with"] = (Q("a.Name STARTS WITH 'Floor'"), false),
        ["across ends"] = (Q("a.Name CONTAINS 'Space 1' OR b.Name CONTAINS 'Space 1'"), false),
    };

    public static TheoryData<string, string> Cases()
    {
        var data = new TheoryData<string, string>();
        foreach (var query in Queries.Keys)
            foreach (var caller in Callers.Keys)
                data.Add(query, caller);
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task FilteredGraph_IsWhatFilteringTheWholeGraphGave(string queryName, string callerName)
    {
        var (query, narrows) = Queries[queryName];
        var graph = new SampleGraph();
        var accessRights = Substitute.For<IAccessRightsProvider>();
        accessRights.ReturnsRights(
        [
            .. Callers["reads all"].Select(classification => Right(classification, "11111111-1111-1111-1111-111111111111")),
            .. Callers["reads building and space"].Select(classification => Right(classification, "22222222-2222-2222-2222-222222222222")),
        ]);
        var group = callerName switch
        {
            "reads all" => "11111111-1111-1111-1111-111111111111",
            "reads building and space" => "22222222-2222-2222-2222-222222222222",
            _ => "33333333-3333-3333-3333-333333333333",
        };
        var userGroups = Substitute.For<IUserGroupProvider>();
        userGroups.GetUserGroupIdsAsync(Token, Arg.Any<CancellationToken>()).Returns([group]);
        var ontology = Substitute.For<IOntologyProvider>();
        ontology.GetRelationLabelsAsync(Arg.Any<CancellationToken>()).Returns(new Dictionary<string, string>());

        var repository = Substitute.For<IInstanceRepository>();
        repository.ReturnsGraph(graph.WholeGraph(), graph.Values);
        repository.GetMetadata(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(call => graph.Metadata(call.ArgAt<IReadOnlyCollection<string>>(0)));

        var service = new GraphService(NullLogger<GraphService>.Instance, repository, accessRights, userGroups, new CypherToLinqTranslator(), ontology);
        var useCaseAccessibilities = await accessRights.GetUseCaseAccessibilitiesAsync(UseCaseId, TestContext.Current.CancellationToken);

        Snapshot expected;
        try
        {
            expected = FormerFilter(graph, query, useCaseAccessibilities, Callers[callerName].ToHashSet());
        }
        catch (Exception)
        {
            // The former filter failed on a relation it did not need (a value missing); reading less,
            // the new one may answer. Nothing to compare.
            return;
        }

        var actual = Snapshot.Of(await service.GetFilteredGraphAsync(UseCaseId, query, Token, TestContext.Current.CancellationToken), graph.Ids);

        actual.Instances.ShouldBe(expected.Instances);
        actual.Relations.ShouldBe(expected.Relations);
        if (narrows)
            await repository.DidNotReceiveWithAnyArgs().GetInstances(default, default(IReadOnlyCollection<string>)!, default, default);
        else
            await repository.DidNotReceiveWithAnyArgs().GetRelationCandidates(default, default!, default!, default);
    }

    [Fact]
    public void TheFormerFilterAnswersTheCases_ButTheOneWithAMissingValue()
    {
        var graph = new SampleGraph();
        var accessibilities = Callers["reads all"].ToDictionary(c => c, _ => Accessibility.ReadOnly);
        var failing = Queries.Where(entry => Callers.Values.All(readable =>
        {
            try
            {
                FormerFilter(graph, entry.Value.Query, accessibilities, readable.ToHashSet());
                return false;
            }
            catch (Exception)
            {
                return true;
            }
        })).Select(entry => entry.Key).ToList();

        // Only comparisons that fail for every caller would compare nothing; this one is meant to.
        failing.ShouldBe(["value missing somewhere"]);

        // And they find something, but where nothing is to be found.
        var readable = Callers["reads all"].ToHashSet();
        var empty = Queries
            .Where(entry => entry.Key != "value missing somewhere")
            .Where(entry => FormerFilter(graph, entry.Value.Query, accessibilities, readable) is { Instances.Count: 0, Relations.Count: 0 })
            .Select(entry => entry.Key)
            .ToList();
        empty.ShouldBe(["object of a classification without right", "no match"], ignoreOrder: true);
    }

    /// <summary>A query over subject a, predicate r and object b.</summary>
    private static string Q(string where, string returns = "a, r, b") => $"MATCH (a)-[r]->(b)\nWHERE {where}\nRETURN {returns}";

    /// <summary>A query over the relations in the other direction: b is the subject.</summary>
    private static string Q2(string where, string returns) => $"MATCH (a)<-[r]-(b)\nWHERE {where}\nRETURN {returns}";

    private static AccessRight Right(string classificationId, string userGroupId) => new()
    {
        UseCaseId = UseCaseId,
        UserGroupId = Guid.Parse(userGroupId),
        ClassificationIdentifier = classificationId,
        Right = PropertyRight.Read,
    };

    /// <summary>
    /// The former filter: every instance of the use case read with its relations, the values loaded
    /// for the readable ones, and the query applied to every relation in memory.
    /// </summary>
    private static Snapshot FormerFilter(
        SampleGraph graph, string query, IReadOnlyDictionary<string, Accessibility> accessibilities, IReadOnlySet<string> readable)
    {
        var translation = new CypherToLinqTranslator().InterpreteCypher(query, new CypherToLinqTranslator.RelationVariableNames
        {
            Subject = nameof(FormerRelation.SubjectInstance),
            Predicate = nameof(FormerRelation.Predicate),
            Object = nameof(FormerRelation.ObjectInstance),
        });

        var instances = graph.WholeGraph().Where(instance => accessibilities.ContainsKey(instance.ClassificationId)).ToList();
        var ids = instances.Select(instance => instance.Id).ToHashSet();
        var relations = instances.SelectMany(instance => instance.Relations).Distinct()
            .Where(relation => ids.Contains(relation.SubjectId) || ids.Contains(relation.ObjectId))
            .ToList();

        foreach (var instance in instances.Where(instance => readable.Contains(instance.ClassificationId)))
            instance.Properties = graph.Values.GetValueOrDefault(instance.Id) ?? [];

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

        foreach (var relation in matching)
        {
            relation.SubjectInstance = translation.ReturnContainsSubject ? relation.SubjectInstance : new Instance();
            relation.Predicate = translation.ReturnContainsPredicate ? relation.Predicate : new FormerPredicate();
            relation.ObjectInstance = translation.ReturnContainsObject ? relation.ObjectInstance : new Instance();
        }

        var shown = matching
            .SelectMany(relation => new[] { relation.SubjectInstance, relation.ObjectInstance })
            .Where(instance => !string.IsNullOrEmpty(instance.ClassificationId))
            .DistinctBy(instance => instance.Id)
            .Select(instance => (instance, accessibilities.GetValueOrDefault(instance.ClassificationId, Accessibility.None)));

        var shownRelations = translation.ReturnContainsPredicate
            ? matching.Select(relation => new InstanceRelation
            {
                SubjectId = relation.SubjectInstance.Id,
                PredicateUri = relation.Predicate.Label,
                ObjectId = relation.ObjectInstance.Id,
            })
            : [];

        return Snapshot.Of(new GraphResult { Instances = shown.ToList(), Relations = shownRelations.ToList() }, graph.Ids);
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

    /// <summary>A graph result compared regardless of order; an end that is no instance (a placeholder with a random ID) as <c>?</c>.</summary>
    private sealed record Snapshot(List<string> Instances, List<string> Relations)
    {
        public static Snapshot Of(GraphResult result, IReadOnlySet<string> ids)
        {
            string End(string id) => ids.Contains(id) ? id : "?";

            return new(
                result.Instances.Select(entry => $"{entry.instance.Id} {entry.instance.Name} {entry.instance.ClassificationId} {entry.accessibility}").Order().ToList(),
                result.Relations.Select(relation => $"{End(relation.SubjectId)} {relation.PredicateUri} {End(relation.ObjectId)}").Order().ToList());
        }
    }

    /// <summary>
    /// Buildings with addresses, floors, spaces and walls, sensors about spaces of a classification
    /// without right, a relation of a space to itself, and values with gaps.
    /// </summary>
    private sealed class SampleGraph
    {
        private readonly List<(string Id, string Name, string ClassificationId)> _nodes = [];
        private readonly List<InstanceRelation> _relations = [];

        public SampleGraph()
        {
            for (var b = 0; b < 3; b++)
            {
                Node($"building-{b}", $"Building {b}", Building, new() { ["urn:p:height"] = $"{10 + b}" });
                Node($"address-{b}", $"Street {b}", Address, new() { ["urn:p:street"] = $"Street {b}" });
                Relation($"building-{b}", HasAddress, $"address-{b}");
            }

            for (var f = 0; f < 6; f++)
            {
                Node($"floor-{f}", $"Floor {f}", Floor, []);
                Relation($"building-{f / 2}", HasFloor, $"floor-{f}");
            }

            for (var s = 0; s < 12; s++)
            {
                // Space 5 has no area: a filter on it fails there.
                var values = new Dictionary<string, string> { ["urn:p:type"] = s % 3 == 0 ? "Office" : "Lab" };
                if (s != 5)
                    values["urn:p:area"] = $"{10 + s * 5}";
                Node($"space-{s}", $"Space {s}", Space, values);
                Relation($"floor-{s / 2}", HasSpace, $"space-{s}");
                Node($"wall-{s}", $"Wall {s}", Wall, new() { ["urn:p:material"] = s % 2 == 0 ? "Concrete" : "Brick" });
                Relation($"space-{s}", HasWall, $"wall-{s}");
            }

            for (var x = 0; x < 4; x++)
            {
                Node($"sensor-{x}", $"Sensor {x}", Sensor, new() { ["urn:p:unit"] = "C" });
                Relation($"sensor-{x}", IsAbout, $"space-{x * 3}");
            }

            Relation("space-1", Adjacent, "space-1");
            Relation("space-1", Adjacent, "space-2");

            Ids = _nodes.Select(node => node.Id).ToHashSet();
        }

        /// <summary>The IDs of the instances, to tell placeholders.</summary>
        public IReadOnlySet<string> Ids { get; }

        /// <summary>The stored values by instance.</summary>
        public Dictionary<string, Dictionary<string, string>> Values { get; } = [];

        /// <summary>
        /// Every instance with the relations it is subject or object of, without values, as the
        /// whole graph reads them; new objects on each call.
        /// </summary>
        public List<Instance> WholeGraph() => _nodes
            .Select(node => new Instance
            {
                Id = node.Id,
                Name = node.Name,
                ClassificationId = node.ClassificationId,
                Version = 1,
                Relations = _relations.Where(relation => relation.SubjectId == node.Id || relation.ObjectId == node.Id).ToList(),
            })
            .ToList();

        public IReadOnlyDictionary<string, InstanceMetaData> Metadata(IReadOnlyCollection<string> ids) => _nodes
            .Where(node => ids.Contains(node.Id))
            .ToDictionary(node => node.Id, node => new InstanceMetaData
            {
                Id = node.Id,
                Name = node.Name,
                ClassificationId = node.ClassificationId,
                Properties = new(Values[node.Id]),
            });

        private void Node(string id, string name, string classificationId, Dictionary<string, string> values)
        {
            _nodes.Add((id, name, classificationId));
            Values[id] = values;
        }

        private void Relation(string subjectId, string predicateUri, string objectId) =>
            _relations.Add(new InstanceRelation { SubjectId = subjectId, PredicateUri = predicateUri, ObjectId = objectId });
    }
}
