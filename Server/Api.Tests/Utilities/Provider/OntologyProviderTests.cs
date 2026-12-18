// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Ontology.Contracts;
using Gaeco.Instance.Api.Tests.TestData;
using Gaeco.Instance.Api.Utilities.Provider;
using Shouldly;
using Xunit;

namespace Gaeco.Instance.Api.Tests.Utilities.Provider;

/// <summary>
/// Runs ontology events through the real projection and checks the relation suggestions and labels
/// the provider derives from it.
/// </summary>
public sealed class OntologyProviderTests : IAsyncLifetime
{
    private const string Ont = "https://example.org/ont#";
    private const string Thing = Ont + "Thing";
    private const string Building = Ont + "Building";
    private const string Office = Ont + "Office";
    private const string Address = Ont + "Address";
    private const string Street = Ont + "Street";
    private const string Site = Ont + "Site";
    private const string Room = Ont + "Room";
    private const string Floor = Ont + "Floor";
    private const string HasAddress = Ont + "hasAddress";
    private const string Contains = Ont + "contains";

    // Ordinal order decides which ontology's label wins.
    private static readonly Guid HierarchyOntology = Guid.Parse("1a1e0000-0000-0000-0000-000000000001");
    private static readonly Guid RelationOntology = Guid.Parse("2b2e0000-0000-0000-0000-000000000002");

    private OntologyProjectionDatabase _database = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _database = await OntologyProjectionDatabase.CreateAsync();

    public ValueTask DisposeAsync() => _database.DisposeAsync();

    /// <summary>The hierarchy in one ontology, the relations using it in another.</summary>
    private static OntologyUpserted Hierarchy(string? hasAddressLabel = null) => new()
    {
        OntologyId = HierarchyOntology,
        Name = "Hierarchy",
        Classes =
        [
            new OntologyClassContent { Uri = Building, SubClassOf = [Thing] },
            new OntologyClassContent { Uri = Office, SubClassOf = [Building] },
            new OntologyClassContent { Uri = Street, SubClassOf = [Address] }
        ],
        Predicates = [new OntologyPredicateContent { Uri = HasAddress, Label = hasAddressLabel }]
    };

    private static OntologyUpserted Relations(params OntologyRelationContent[] relations) => new()
    {
        OntologyId = RelationOntology,
        Name = "Relations",
        Predicates =
        [
            new OntologyPredicateContent { Uri = HasAddress, Label = "has address" },
            new OntologyPredicateContent { Uri = Contains }
        ],
        Relations = relations
    };

    private static readonly OntologyRelationContent ThingHasAddress =
        new() { Subjects = [Thing], PredicateUri = HasAddress, Objects = [Address] };

    private static (string, string, string, string)[] Sorted(IEnumerable<OntologyTriple> triples) =>
        triples.Select(t => (t.DomainUri, t.PropertyUri, t.RangeUri, t.Label)).Order().ToArray();

    [Fact]
    public async Task A_class_gets_the_relations_of_its_superclasses_as_subject_with_the_object_expanded_to_subclasses()
    {
        await _database.ApplyAsync(Hierarchy(), Relations(ThingHasAddress));

        var triples = await _database.ReadAsync(p => p.GetRelationsForClassAsync(Building, Ct));

        Sorted(triples).ShouldBe(
        [
            (Building, HasAddress, Address, "has address"),
            (Building, HasAddress, Street, "has address")
        ]);
    }

    [Fact]
    public async Task A_class_gets_the_relations_of_its_superclasses_as_object_with_the_subject_expanded_to_subclasses()
    {
        await _database.ApplyAsync(Hierarchy(), Relations(ThingHasAddress));

        var triples = await _database.ReadAsync(p => p.GetRelationsForClassAsync(Street, Ct));

        Sorted(triples).ShouldBe(
        [
            (Building, HasAddress, Street, "has address"),
            (Office, HasAddress, Street, "has address"),
            (Thing, HasAddress, Street, "has address")
        ]);
    }

    [Theory]
    [InlineData("http://www.w3.org/2002/07/owl#Thing")]
    [InlineData("http://www.w3.org/2000/01/rdf-schema#Resource")]
    public async Task A_range_of_every_class_ends_at_any_class(string everything)
    {
        // No class declares owl:Thing as its superclass, yet a relation to it ends at every class.
        await _database.ApplyAsync(Hierarchy(), Relations(
            new OntologyRelationContent { Subjects = [Address], PredicateUri = Contains, Objects = [everything] }));

        var ofRoom = await _database.ReadAsync(p => p.GetRelationsForClassAsync(Room, Ct));
        var ofAddress = await _database.ReadAsync(p => p.GetRelationsForClassAsync(Address, Ct));

        Sorted(ofRoom).ShouldBe(
        [
            (Address, Contains, Room, "contains"),
            (Street, Contains, Room, "contains")
        ]);
        Sorted(ofAddress).ShouldContain((Address, Contains, everything, "contains"));
    }

    [Fact]
    public async Task A_domain_of_every_class_starts_at_any_class_and_is_not_expanded()
    {
        const string everything = "http://www.w3.org/2002/07/owl#Thing";
        // Building declares owl:Thing as its superclass, as exported ontologies often do.
        await _database.ApplyAsync(
            Hierarchy() with { Classes = [new OntologyClassContent { Uri = Building, SubClassOf = [everything] }] },
            Relations(new OntologyRelationContent { Subjects = [everything], PredicateUri = HasAddress, Objects = [Address] }));

        var ofRoom = await _database.ReadAsync(p => p.GetRelationsForClassAsync(Room, Ct));
        var ofAddress = await _database.ReadAsync(p => p.GetRelationsForClassAsync(Address, Ct));

        Sorted(ofRoom).ShouldBe([(Room, HasAddress, Address, "has address")]);
        // Address is a Thing as well; Building, a declared subclass of owl:Thing, is not listed.
        Sorted(ofAddress).ShouldBe([(everything, HasAddress, Address, "has address"), (Address, HasAddress, Address, "has address")]);
    }

    [Fact]
    public async Task A_superclass_on_both_ends_returns_only_relations_with_the_class_itself_on_one_end()
    {
        // Thing contains Thing: every class is a Thing, yet Office gets only its own relations,
        // not every pair of subclasses.
        await _database.ApplyAsync(Hierarchy(), Relations(
            new OntologyRelationContent { Subjects = [Thing], PredicateUri = Contains, Objects = [Thing] }));

        var triples = await _database.ReadAsync(p => p.GetRelationsForClassAsync(Office, Ct));

        Sorted(triples).ShouldBe(
        [
            (Building, Contains, Office, "contains"),
            (Office, Contains, Building, "contains"),
            (Office, Contains, Office, "contains"),
            (Office, Contains, Thing, "contains"),
            (Thing, Contains, Office, "contains")
        ]);
    }

    [Fact]
    public async Task Only_the_pairs_of_a_relation_with_the_class_on_one_end_are_returned()
    {
        await _database.ApplyAsync(Hierarchy(), Relations(
            new OntologyRelationContent { Subjects = [Building, Site], PredicateUri = Contains, Objects = [Floor, Room] }));

        var triples = await _database.ReadAsync(p => p.GetRelationsForClassAsync(Room, Ct));

        Sorted(triples).ShouldBe(
        [
            (Building, Contains, Room, "contains"),
            (Office, Contains, Room, "contains"),
            (Site, Contains, Room, "contains")
        ]);
    }

    [Fact]
    public async Task The_same_relation_in_two_ontologies_is_returned_once()
    {
        await _database.ApplyAsync(
            Hierarchy() with { Relations = [ThingHasAddress] },
            Relations(ThingHasAddress));

        var triples = await _database.ReadAsync(p => p.GetRelationsForClassAsync(Thing, Ct));

        triples.Count.ShouldBe(2);
        triples.Select(t => t.Label).Distinct().ShouldBe(["has address"]);
    }

    [Fact]
    public async Task A_class_without_relations_gets_none()
    {
        await _database.ApplyAsync(Hierarchy(), Relations(ThingHasAddress));

        var triples = await _database.ReadAsync(p => p.GetRelationsForClassAsync(Ont + "Unknown", Ct));

        triples.ShouldBeEmpty();
    }

    [Fact]
    public async Task Labels_take_the_first_label_in_ontology_order_and_fall_back_to_the_local_name()
    {
        await _database.ApplyAsync(Hierarchy(hasAddressLabel: "address of"), Relations(
            ThingHasAddress,
            new OntologyRelationContent { Subjects = [Building], PredicateUri = Contains, Objects = [Room] },
            new OntologyRelationContent { Subjects = [Building], PredicateUri = Ont + "undeclared", Objects = [Site] }));

        var labels = await _database.ReadAsync(p => p.GetRelationLabelsAsync(Ct));
        var triples = await _database.ReadAsync(p => p.GetRelationsForClassAsync(Building, Ct));

        labels.ShouldBe(new Dictionary<string, string> { [HasAddress] = "address of", [Contains] = "contains" }, ignoreOrder: true);
        triples.Single(t => t.DomainUri == Building && t.RangeUri == Site).Label.ShouldBe("undeclared");
    }

    [Fact]
    public async Task A_label_of_null_is_skipped_for_the_next_ontology()
    {
        await _database.ApplyAsync(Hierarchy(hasAddressLabel: null), Relations(ThingHasAddress));

        var labels = await _database.ReadAsync(p => p.GetRelationLabelsAsync(Ct));

        labels[HasAddress].ShouldBe("has address");
    }

    [Fact]
    public async Task The_cache_is_kept_while_the_projection_is_unchanged_and_reloaded_when_it_changes()
    {
        await _database.ApplyAsync(Hierarchy(), Relations(ThingHasAddress));
        var first = await _database.ReadAsync(p => p.GetRelationLabelsAsync(Ct));
        var unchanged = await _database.ReadAsync(p => p.GetRelationLabelsAsync(Ct));

        await _database.ApplyAsync(Hierarchy(hasAddressLabel: "address of"));
        var relabelled = await _database.ReadAsync(p => p.GetRelationLabelsAsync(Ct));

        await _database.ApplyAsync(new OntologyDeleted { OntologyId = RelationOntology });
        var afterDelete = await _database.ReadAsync(p => p.GetRelationLabelsAsync(Ct));
        var triplesAfterDelete = await _database.ReadAsync(p => p.GetRelationsForClassAsync(Building, Ct));

        unchanged.ShouldBeSameAs(first);
        first[HasAddress].ShouldBe("has address");
        relabelled[HasAddress].ShouldBe("address of");
        afterDelete.Keys.ShouldBe([HasAddress]);
        triplesAfterDelete.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_changed_hierarchy_reaches_the_relations()
    {
        await _database.ApplyAsync(Hierarchy(), Relations(ThingHasAddress));
        var before = await _database.ReadAsync(p => p.GetRelationsForClassAsync(Room, Ct));

        await _database.ApplyAsync(Hierarchy() with
        {
            Classes = [.. Hierarchy().Classes!, new OntologyClassContent { Uri = Room, SubClassOf = [Building] }]
        });
        var after = await _database.ReadAsync(p => p.GetRelationsForClassAsync(Room, Ct));

        before.ShouldBeEmpty();
        after.Where(t => t.DomainUri == Room).Select(t => t.RangeUri).Order().ShouldBe([Address, Street]);
    }
}
