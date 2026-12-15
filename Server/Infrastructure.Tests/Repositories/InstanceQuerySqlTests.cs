// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Domain.Models.Navigation;
using Gaeco.Instance.Infrastructure.Repositories;
using Shouldly;

namespace Gaeco.Instance.Infrastructure.Tests.Repositories;

/// <summary>
/// The SQL of a list stays within the active elements the use case holds, reads every value only
/// where the classification may read it, and carries all input as parameters.
/// </summary>
public class InstanceQuerySqlTests
{
    private static readonly Guid UseCase = Guid.Parse("0e5ac0de-0000-4000-8000-000000000001");
    private const string Room = "urn:room";
    private const string Door = "urn:door";
    private const string Area = "urn:area";

    private static InstanceQuery Query(Action<InstanceQuery>? change = null)
    {
        var query = new InstanceQuery
        {
            UseCaseId = UseCase,
            ClassificationIds = [Room, Door],
            ReadableProperties = new Dictionary<string, IReadOnlyCollection<string>>
            {
                [Room] = [Area],
                [Door] = [],
            },
        };
        change?.Invoke(query);
        return query;
    }

    [Fact]
    public void A_list_holds_the_active_elements_of_the_use_case()
    {
        var sql = new InstanceQuerySql(Query());

        var where = sql.Where();

        where.ShouldContain("instance_membership");
        where.ShouldContain("m.\"Status\" <>");
        sql.Parameters.ShouldContain(p => Equals(p.Value, UseCase));
        sql.Parameters.ShouldContain(p => Equals(p.Value, "archived"));
    }

    [Fact]
    public void Neighbours_come_from_the_relations_the_use_case_holds_in_both_directions()
    {
        var sql = new InstanceQuerySql(Query(q =>
        {
            q.NeighboursOf = "storey";
            q.Relations = [new FollowedRelation("urn:contains", RelationDirection.Outgoing), new FollowedRelation("urn:partOf", RelationDirection.Incoming)];
        }));

        var where = sql.Where();

        where.ShouldContain("r.subject_id = ");
        where.ShouldContain("r.object_id = m.\"Id\"");
        where.ShouldContain("r.object_id = ");
        where.ShouldContain("r.subject_id = m.\"Id\"");
        sql.Parameters.ShouldContain(p => Equals(p.Value, "storey"));
        HasArray(sql, "urn:contains").ShouldBeTrue();
        HasArray(sql, "urn:partOf").ShouldBeTrue();
    }

    [Fact]
    public void A_value_is_read_only_where_the_classification_may_read_it()
    {
        var sql = new InstanceQuerySql(Query());

        var value = sql.Value(Area);

        value.ShouldStartWith("(CASE WHEN m.\"ClassificationId\" = ANY(");
        HasArray(sql, Room).ShouldBeTrue();
    }

    [Fact]
    public void The_search_looks_into_readable_values_only()
    {
        var sql = new InstanceQuerySql(Query(q => q.Search = "50%"));

        var where = sql.Where();

        where.ShouldContain("jsonb_each_text");
        sql.Parameters.ShouldContain(p => Equals(p.Value, "%50\\%%"));
        // The door may read nothing, so only the name is searched for it.
        sql.Parameters.ShouldNotContain(p => Equals(p.Value, Door));
    }

    [Fact]
    public void A_number_filter_refuses_a_value_that_is_no_number()
    {
        var sql = new InstanceQuerySql(Query(q => q.Filters = [new PropertyFilter { PropertyId = Area, Operator = FilterOperator.AtLeast, Values = ["ten"] }]));

        Should.Throw<ArgumentException>(() => sql.Where());
    }

    [Fact]
    public void The_count_of_a_key_ignores_its_own_filter()
    {
        var query = Query(q => q.Filters = [new PropertyFilter { PropertyId = Area, Operator = FilterOperator.In, Values = ["12"] }]);

        var counted = new InstanceQuerySql(query);
        counted.ValueCountSql(Area);
        HasArray(counted, "12").ShouldBeFalse();

        var listed = new InstanceQuerySql(query);
        listed.CountSql();
        HasArray(listed, "12").ShouldBeTrue();
    }

    [Fact]
    public void Pages_end_on_the_id_so_they_never_overlap()
    {
        var sql = new InstanceQuerySql(Query(q => q.Sort = [new SortKey { Key = Area, Descending = true }]));

        var order = sql.OrderBy();

        order.ShouldEndWith("m.\"Id\" ASC");
        order.ShouldContain("DESC NULLS LAST");
        order.ShouldContain("lower(m.\"Name\") ASC");
    }

    [Fact]
    public void A_list_narrowed_to_elements_holds_only_those()
    {
        var sql = new InstanceQuerySql(Query(q => q.InstanceIds = ["room-1", "room-2"]));

        var where = sql.Where();

        where.ShouldContain("m.\"Id\" = ANY(");
        HasArray(sql, "room-1", "room-2").ShouldBeTrue();
        new InstanceQuerySql(Query()).Where().ShouldNotContain("m.\"Id\" = ANY(");
    }

    [Fact]
    public void A_filter_on_the_name_key_filters_the_name()
    {
        var sql = new InstanceQuerySql(Query(q => q.Filters = [new PropertyFilter { PropertyId = SortKey.Name, Operator = FilterOperator.Contains, Values = ["Lab"] }]));

        var where = sql.Where();

        where.ShouldContain("NULLIF(m.\"Name\", '') ILIKE");
        sql.Parameters.ShouldContain(p => Equals(p.Value, "%Lab%"));
    }

    /// <summary>Whether a parameter carries exactly these values as an array.</summary>
    private static bool HasArray(InstanceQuerySql sql, params string[] values) =>
        sql.Parameters.Any(p => p.Value is string[] array && array.SequenceEqual(values));
}
