// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Text;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Navigation;
using Npgsql;
using NpgsqlTypes;

namespace Gaeco.Instance.Infrastructure.Repositories;

/// <summary>
/// Turns an <see cref="InstanceQuery"/> into SQL over the metadata rows (alias <c>m</c>) of the
/// active elements a use case holds; the neighbours of an element come from the relations the use
/// case holds. The <c>Properties</c> column holds the values as <c>jsonb</c> keyed by property
/// identifier; every value is read through <see cref="Value"/>, which yields <c>NULL</c> for a
/// classification that may not read the property, so search, filters, sorting and counts never see
/// a value the caller may not read. All input travels as parameters.
/// </summary>
public sealed class InstanceQuerySql
{
    /// <summary>The metadata table, quoted.</summary>
    public const string Table = "\"InstanceMetadata\"";

    private const string NumberPattern = "'^-?[0-9]+([.,][0-9]+)?$'";

    private readonly InstanceQuery _query;
    private readonly List<NpgsqlParameter> _parameters = [];
    private readonly Dictionary<string, string> _readersParameter = new(StringComparer.Ordinal);

    /// <summary>Prepares the SQL of a query.</summary>
    public InstanceQuerySql(InstanceQuery query)
    {
        _query = query;
    }

    /// <summary>The parameters the SQL refers to; collected while building, so read them after building.</summary>
    public IReadOnlyList<NpgsqlParameter> Parameters => _parameters;

    /// <summary>
    /// The condition the listed elements meet, optionally without the filter on one key (for the
    /// value counts of that key).
    /// </summary>
    public string Where(string? withoutFilterOn = null)
    {
        var useCase = Add(NpgsqlDbType.Uuid, _query.UseCaseId);
        var conditions = new List<string>
        {
            $"m.\"ClassificationId\" = ANY({Add(NpgsqlDbType.Array | NpgsqlDbType.Text, _query.ClassificationIds.ToArray())})",
            $"m.\"Status\" <> {Add(NpgsqlDbType.Text, InstanceStatus.Archived)}",
            $"EXISTS (SELECT 1 FROM instance_membership AS im WHERE im.instance_id = m.\"Id\" AND im.use_case_id = {useCase})",
        };

        if (_query.InstanceIds is not null)
            conditions.Add($"m.\"Id\" = ANY({Add(NpgsqlDbType.Array | NpgsqlDbType.Text, _query.InstanceIds.ToArray())})");

        if (_query.NeighboursOf is not null)
            conditions.Add(NeighbourCondition(_query.NeighboursOf, useCase));

        if (!string.IsNullOrWhiteSpace(_query.Search))
            conditions.Add(SearchCondition(_query.Search.Trim()));

        foreach (var filter in _query.Filters.Where(f => f.PropertyId != withoutFilterOn))
            conditions.Add(FilterCondition(filter));

        return string.Join(" AND ", conditions.Select(c => $"({c})"));
    }

    /// <summary>The ORDER BY clause, ending with the id so that pages never overlap.</summary>
    public string OrderBy()
    {
        var keys = new List<string>();
        foreach (var sort in _query.Sort)
        {
            var direction = sort.Descending ? "DESC" : "ASC";
            switch (sort.Key)
            {
                case SortKey.Name:
                    keys.Add($"lower(m.\"Name\") {direction}");
                    break;
                case SortKey.Classification:
                    keys.Add($"m.\"ClassificationId\" {direction}");
                    break;
                default:
                    var value = Value(sort.Key);
                    keys.Add($"{Number(value)} {direction} NULLS LAST");
                    keys.Add($"lower({value}) {direction} NULLS LAST");
                    break;
            }
        }

        if (!_query.Sort.Any(s => s.Key == SortKey.Name))
            keys.Add("lower(m.\"Name\") ASC");

        keys.Add("m.\"Id\" ASC");
        return string.Join(", ", keys);
    }

    /// <summary>The page of elements.</summary>
    public string PageSql() =>
        $"SELECT m.* FROM {Table} AS m WHERE {Where()} ORDER BY {OrderBy()} " +
        $"LIMIT {Add(NpgsqlDbType.Integer, Math.Clamp(_query.Take, 0, 1000))} OFFSET {Add(NpgsqlDbType.Integer, Math.Max(_query.Skip, 0))}";

    /// <summary>The number of matching elements, as column <c>Value</c>.</summary>
    public string CountSql() => $"SELECT count(*)::int AS \"Value\" FROM {Table} AS m WHERE {Where()}";

    /// <summary>How often each value of a key occurs, as columns <c>Value</c> and <c>Count</c>.</summary>
    public string ValueCountSql(string key) =>
        $"SELECT {CountExpression(key)} AS \"Value\", count(*)::int AS \"Count\" FROM {Table} AS m " +
        $"WHERE {Where(withoutFilterOn: key)} GROUP BY 1 ORDER BY 2 DESC, 1 ASC NULLS LAST";

    /// <summary>
    /// The value of a property, or <c>NULL</c> where it is empty or the element's classification may
    /// not read it.
    /// </summary>
    public string Value(string propertyId)
    {
        if (!_readersParameter.TryGetValue(propertyId, out var readers))
        {
            var classifications = _query.ReadableProperties
                .Where(entry => entry.Value.Contains(propertyId))
                .Select(entry => entry.Key)
                .ToArray();
            readers = Add(NpgsqlDbType.Array | NpgsqlDbType.Text, classifications);
            _readersParameter[propertyId] = readers;
        }

        var key = Add(NpgsqlDbType.Text, propertyId);
        return $"(CASE WHEN m.\"ClassificationId\" = ANY({readers}) THEN NULLIF(m.\"Properties\" ->> {key}, '') END)";
    }

    private string CountExpression(string key) => key == SortKey.Classification ? "m.\"ClassificationId\"" : Value(key);

    private string NeighbourCondition(string elementId, string useCase)
    {
        var element = Add(NpgsqlDbType.Text, elementId);
        var outgoing = _query.Relations.Where(r => r.Direction == RelationDirection.Outgoing).Select(r => r.PredicateUri).Distinct().ToArray();
        var incoming = _query.Relations.Where(r => r.Direction == RelationDirection.Incoming).Select(r => r.PredicateUri).Distinct().ToArray();

        var branches = new List<string>();
        if (outgoing.Length > 0)
        {
            branches.Add(
                $"EXISTS (SELECT 1 FROM relation_membership AS r WHERE r.use_case_id = {useCase} AND r.subject_id = {element} " +
                $"AND r.predicate_uri = ANY({Add(NpgsqlDbType.Array | NpgsqlDbType.Text, outgoing)}) AND r.object_id = m.\"Id\")");
        }

        if (incoming.Length > 0)
        {
            branches.Add(
                $"EXISTS (SELECT 1 FROM relation_membership AS r WHERE r.use_case_id = {useCase} AND r.object_id = {element} " +
                $"AND r.predicate_uri = ANY({Add(NpgsqlDbType.Array | NpgsqlDbType.Text, incoming)}) AND r.subject_id = m.\"Id\")");
        }

        return branches.Count == 0 ? "FALSE" : string.Join(" OR ", branches);
    }

    private static string Number(string value) =>
        $"(CASE WHEN {value} ~ {NumberPattern} THEN replace({value}, ',', '.')::numeric END)";

    private string SearchCondition(string search)
    {
        var pattern = Add(NpgsqlDbType.Text, $"%{EscapeLike(search)}%");
        var perClassification = _query.ReadableProperties
            .Where(entry => entry.Value.Count > 0 && _query.ClassificationIds.Contains(entry.Key))
            .Select(entry =>
                $"(m.\"ClassificationId\" = {Add(NpgsqlDbType.Text, entry.Key)} AND EXISTS (" +
                $"SELECT 1 FROM jsonb_each_text(m.\"Properties\") AS kv " +
                $"WHERE kv.key = ANY({Add(NpgsqlDbType.Array | NpgsqlDbType.Text, entry.Value.ToArray())}) AND kv.value ILIKE {pattern}))")
            .ToList();

        return string.Join(" OR ", new[] { $"m.\"Name\" ILIKE {pattern}" }.Concat(perClassification));
    }

    private string FilterCondition(PropertyFilter filter)
    {
        var value = filter.PropertyId == SortKey.Name ? "NULLIF(m.\"Name\", '')" : Value(filter.PropertyId);
        var first = filter.Values.FirstOrDefault() ?? string.Empty;

        return filter.Operator switch
        {
            FilterOperator.In => $"{value} = ANY({Add(NpgsqlDbType.Array | NpgsqlDbType.Text, filter.Values.ToArray())})",
            FilterOperator.NotIn => $"{value} IS NULL OR NOT ({value} = ANY({Add(NpgsqlDbType.Array | NpgsqlDbType.Text, filter.Values.ToArray())}))",
            FilterOperator.Contains => $"{value} ILIKE {Add(NpgsqlDbType.Text, $"%{EscapeLike(first)}%")}",
            FilterOperator.AtLeast => $"{Number(value)} >= {Add(NpgsqlDbType.Numeric, ParseNumber(first))}",
            FilterOperator.AtMost => $"{Number(value)} <= {Add(NpgsqlDbType.Numeric, ParseNumber(first))}",
            // ISO 8601 strings sort like the dates they describe; the stored value is cut to the
            // precision of the bound, so "2026-11-11" includes the whole day.
            FilterOperator.From => $"left({value}, {Add(NpgsqlDbType.Integer, first.Length)}) >= {Add(NpgsqlDbType.Text, first)}",
            FilterOperator.Until => $"left({value}, {Add(NpgsqlDbType.Integer, first.Length)}) <= {Add(NpgsqlDbType.Text, first)}",
            FilterOperator.Recorded => $"{value} IS NOT NULL",
            FilterOperator.NotRecorded => $"{value} IS NULL",
            _ => "FALSE",
        };
    }

    private static decimal ParseNumber(string value) =>
        decimal.TryParse(value.Replace(',', '.'), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var number)
            ? number
            : throw new ArgumentException($"'{value}' is not a number.");

    private static string EscapeLike(string text)
    {
        var escaped = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c is '\\' or '%' or '_')
                escaped.Append('\\');
            escaped.Append(c);
        }
        return escaped.ToString();
    }

    private string Add(NpgsqlDbType type, object value)
    {
        var name = $"@q{_parameters.Count}";
        _parameters.Add(new NpgsqlParameter(name, type) { Value = value });
        return name;
    }
}
