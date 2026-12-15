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
using System.Linq.Expressions;
using System.Reflection;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Graph;

namespace Gaeco.Instance.Api.Services;

using Instance = Gaeco.Instance.Domain.Models.Instance;

/// <summary>A relation as the filter of a graph sees it: subject, predicate and object.</summary>
internal sealed class DetailedRelation
{
    /// <summary>The subject; a placeholder without classification when it is not an instance read.</summary>
    public Instance SubjectInstance { get; set; } = new();

    /// <summary>The predicate.</summary>
    public ReducedRelation Predicate { get; set; } = new();

    /// <summary>The object; a placeholder without classification when it is not an instance read.</summary>
    public Instance ObjectInstance { get; set; } = new();
}

/// <summary>The predicate of a <see cref="DetailedRelation"/>.</summary>
internal sealed class ReducedRelation
{
    /// <summary>The predicate URI; named <c>Label</c> because queries reference it as <c>r.Label</c>.</summary>
    public string Label { get; set; } = string.Empty;
}

/// <summary>
/// The condition of a filtered graph on its relations, and what of it the database can resolve: the
/// parts of the top-level conjunction that read only the predicate, only the subject or only the
/// object. A relation matches only when every part holds, so each part narrows what is read; the
/// whole condition is applied afterwards to what was read.
/// </summary>
internal sealed class RelationFilter
{
    private readonly List<Func<DetailedRelation, bool>> _predicateParts = [];
    private readonly List<(InstanceCondition Condition, Func<DetailedRelation, bool> Test)> _subjectParts = [];
    private readonly List<(InstanceCondition Condition, Func<DetailedRelation, bool> Test)> _objectParts = [];

    private RelationFilter(Expression<Func<DetailedRelation, bool>> lambda)
    {
        Matches = lambda.Compile();

        var reads = new MemberReads(lambda.Parameters[0]);
        reads.Visit(lambda.Body);
        ReadsProperties = reads.Instance.Contains(nameof(Instance.Properties));
        ReadsRelations = reads.Instance.Contains(nameof(Instance.Relations));

        foreach (var part in Conjuncts(lambda.Body))
        {
            var partReads = new MemberReads(lambda.Parameters[0]);
            partReads.Visit(part);
            if (partReads.Other || partReads.Slots.Count != 1)
                continue;

            var test = Expression.Lambda<Func<DetailedRelation, bool>>(part, lambda.Parameters).Compile();
            switch (partReads.Slots.Single())
            {
                case nameof(DetailedRelation.Predicate):
                    _predicateParts.Add(test);
                    break;
                case nameof(DetailedRelation.SubjectInstance) when Translate(part, lambda.Parameters[0]) is { } condition:
                    _subjectParts.Add((condition, test));
                    break;
                case nameof(DetailedRelation.ObjectInstance) when Translate(part, lambda.Parameters[0]) is { } condition:
                    _objectParts.Add((condition, test));
                    break;
            }
        }
    }

    /// <summary>Whether a relation matches.</summary>
    public Func<DetailedRelation, bool> Matches { get; }

    /// <summary>Whether the condition reads property values, which are then loaded for the instances read.</summary>
    public bool ReadsProperties { get; }

    /// <summary>Whether the condition reads the relations of an instance, which only the whole graph has.</summary>
    public bool ReadsRelations { get; }

    /// <summary>Whether any part narrows the predicates.</summary>
    public bool NarrowsPredicates => _predicateParts.Count > 0;

    /// <summary>Parses the Linq condition of a translated query.</summary>
    /// <exception cref="Exception">The condition is not valid Linq; see <see cref="DynamicExpressionParser"/>.</exception>
    public static RelationFilter Parse(string linqWhere) =>
        new(DynamicExpressionParser.ParseLambda<DetailedRelation, bool>(ParsingConfig.Default, false, linqWhere));

    /// <summary>
    /// The predicates among <paramref name="known"/> a matching relation may have, or <c>null</c>
    /// when that are all of them.
    /// </summary>
    public IReadOnlyCollection<string>? Predicates(IReadOnlyCollection<string> known)
    {
        if (_predicateParts.Count == 0)
            return null;

        var allowed = known.Where(predicate =>
        {
            var relation = new DetailedRelation { Predicate = new ReducedRelation { Label = predicate } };
            return _predicateParts.All(part => Holds(part, relation));
        }).ToList();

        return allowed.Count == known.Count ? null : allowed;
    }

    /// <summary>The condition the subject of a matching relation meets, or <c>null</c> when there is none.</summary>
    public InstanceCondition? Subject => Narrowing(_subjectParts, placeholder => new DetailedRelation { SubjectInstance = placeholder });

    /// <summary>The condition the object of a matching relation meets, or <c>null</c> when there is none.</summary>
    public InstanceCondition? Object => Narrowing(_objectParts, placeholder => new DetailedRelation { ObjectInstance = placeholder });

    /// <summary>
    /// The parts on one end as one condition on the instances read. An end that is not an instance
    /// read is a placeholder; when it could meet every part, the end cannot be narrowed to instances.
    /// </summary>
    private static InstanceCondition? Narrowing(
        List<(InstanceCondition Condition, Func<DetailedRelation, bool> Test)> parts, Func<Instance, DetailedRelation> at)
    {
        if (parts.Count == 0)
            return null;

        var placeholder = at(new Instance());
        if (parts.All(part => Holds(part.Test, placeholder)))
            return null;

        return parts.Count == 1 ? parts[0].Condition : new AllOf(parts.Select(part => part.Condition).ToList());
    }

    /// <summary>Whether a part holds; a part that fails on a relation cannot let it match.</summary>
    private static bool Holds(Func<DetailedRelation, bool> part, DetailedRelation relation)
    {
        try
        {
            return part(relation);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>The parts of the top-level conjunction.</summary>
    private static IEnumerable<Expression> Conjuncts(Expression body) =>
        body is BinaryExpression { NodeType: ExpressionType.AndAlso } and
            ? Conjuncts(and.Left).Concat(Conjuncts(and.Right))
            : [body];

    /// <summary>
    /// The part as a condition on the end it reads, or <c>null</c> when it compares other than a
    /// field with a constant text by <c>==</c>, <c>!=</c> or <c>Contains</c>. Those compare
    /// ordinally, as SQL does; <c>StartsWith</c> and <c>EndsWith</c> compare by culture and stay out.
    /// </summary>
    private static InstanceCondition? Translate(Expression part, ParameterExpression relation)
    {
        switch (part)
        {
            case BinaryExpression { NodeType: ExpressionType.AndAlso } and:
                return Translate(and.Left, relation) is { } left && Translate(and.Right, relation) is { } right ? new AllOf([left, right]) : null;
            case BinaryExpression { NodeType: ExpressionType.OrElse } or:
                return Translate(or.Left, relation) is { } first && Translate(or.Right, relation) is { } second ? new AnyOf([first, second]) : null;
            case UnaryExpression { NodeType: ExpressionType.Not } not:
                return Translate(not.Operand, relation) is { } negated ? new NoneOf(negated) : null;
            case BinaryExpression { NodeType: ExpressionType.Equal or ExpressionType.NotEqual } compare
                when compare.Left.Type == typeof(string) && compare.Right.Type == typeof(string):
            {
                (InstanceField Field, string? Key)? field;
                string? value;
                if (FieldOf(compare.Left, relation) is { } onLeft && Constant(compare.Right) is { } constantRight)
                    (field, value) = (onLeft, constantRight);
                else if (FieldOf(compare.Right, relation) is { } onRight && Constant(compare.Left) is { } constantLeft)
                    (field, value) = (onRight, constantLeft);
                else
                    return null;

                var condition = new FieldCondition(field.Value.Field, field.Value.Key, TextComparison.Is, value);
                return compare.NodeType == ExpressionType.Equal ? condition : new NoneOf(condition);
            }
            case MethodCallExpression { Method.Name: nameof(string.Contains), Object: { } target, Arguments: [var argument] } call
                when call.Method.DeclaringType == typeof(string) && argument.Type == typeof(string):
            {
                return FieldOf(target, relation) is { } field && Constant(argument) is { } value
                    ? new FieldCondition(field.Field, field.Key, TextComparison.Contains, value)
                    : null;
            }
            default:
                return null;
        }
    }

    /// <summary>The field of an end the expression reads, or <c>null</c>.</summary>
    private static (InstanceField Field, string? Key)? FieldOf(Expression expression, ParameterExpression relation)
    {
        switch (expression)
        {
            case MemberExpression { Expression: MemberExpression { Expression: var parameter } } member when parameter == relation:
                return member.Member.Name switch
                {
                    nameof(Instance.Id) => (InstanceField.Id, null),
                    nameof(Instance.Name) => (InstanceField.Name, null),
                    nameof(Instance.ClassificationId) => (InstanceField.ClassificationId, null),
                    _ => null,
                };
            case MethodCallExpression { Method.Name: "get_Item", Object: MemberExpression { Member.Name: nameof(Instance.Properties), Expression: MemberExpression { Expression: var parameter } }, Arguments: [var key] }
                when parameter == relation && Constant(key) is { } name:
                return (InstanceField.Property, name);
            default:
                return null;
        }
    }

    /// <summary>The text of a constant, or <c>null</c>.</summary>
    private static string? Constant(Expression expression) =>
        expression is ConstantExpression { Value: string text } ? text : null;

    /// <summary>Which ends of the relation and which fields of an instance an expression reads.</summary>
    private sealed class MemberReads(ParameterExpression relation) : ExpressionVisitor
    {
        /// <summary>The members of the relation read: subject, predicate or object.</summary>
        public HashSet<string> Slots { get; } = new(StringComparer.Ordinal);

        /// <summary>The members of an instance read.</summary>
        public HashSet<string> Instance { get; } = new(StringComparer.Ordinal);

        /// <summary>Whether the relation is used otherwise than through its members.</summary>
        public bool Other { get; private set; }

        protected override Expression VisitMember(MemberExpression node)
        {
            if (node.Expression == relation)
            {
                Slots.Add(node.Member.Name);
                return node;
            }

            if (node.Member is PropertyInfo { DeclaringType: var type } && type == typeof(Instance))
                Instance.Add(node.Member.Name);

            return base.VisitMember(node);
        }

        protected override Expression VisitParameter(ParameterExpression node)
        {
            if (node == relation)
                Other = true;
            return node;
        }
    }
}
