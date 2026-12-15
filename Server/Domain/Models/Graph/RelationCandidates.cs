// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.Instance.Domain.Models.Graph;

/// <summary>
/// Which relations of a use case a filtered graph is read from: those of some predicates, whose
/// subject or object meets a condition. Each part is optional; what is left out does not narrow.
/// </summary>
public sealed class RelationCandidateQuery
{
    /// <summary>The predicates the relations may have; <c>null</c> for any.</summary>
    public IReadOnlyCollection<string>? Predicates { get; init; }

    /// <summary>The condition the subject meets, which has to be one of the instances read; <c>null</c> for any subject.</summary>
    public InstanceCondition? Subject { get; init; }

    /// <summary>The condition the object meets, which has to be one of the instances read; <c>null</c> for any object.</summary>
    public InstanceCondition? Object { get; init; }

    /// <summary>The classifications whose property values a condition reads; elsewhere an instance has no values.</summary>
    public IReadOnlySet<string> ReadableClassifications { get; init; } = new HashSet<string>(StringComparer.Ordinal);
}

/// <summary>The field of an instance a <see cref="FieldCondition"/> compares.</summary>
public enum InstanceField
{
    /// <summary>The ID.</summary>
    Id,

    /// <summary>The name.</summary>
    Name,

    /// <summary>The classification.</summary>
    ClassificationId,

    /// <summary>The value of the property <see cref="FieldCondition.Key"/>.</summary>
    Property,
}

/// <summary>How a <see cref="FieldCondition"/> compares, ordinally, as C# compares strings.</summary>
public enum TextComparison
{
    /// <summary>The field is the value.</summary>
    Is,

    /// <summary>The field contains the value.</summary>
    Contains,
}

/// <summary>
/// A condition on an instance. A comparison of a property is false where the instance has no value
/// for it or its classification is not readable, so a condition is two-valued.
/// </summary>
public abstract record InstanceCondition
{
    /// <summary>Whether <paramref name="instance"/> meets the condition.</summary>
    /// <param name="instance">The stored instance with its values.</param>
    /// <param name="readable">The classifications whose values may be read.</param>
    public abstract bool Holds(InstanceMetaData instance, IReadOnlySet<string> readable);
}

/// <summary>A field compared with a value.</summary>
/// <param name="Field">The field.</param>
/// <param name="Key">The property, for <see cref="InstanceField.Property"/>.</param>
/// <param name="Comparison">How it is compared.</param>
/// <param name="Value">The value.</param>
public sealed record FieldCondition(InstanceField Field, string? Key, TextComparison Comparison, string Value) : InstanceCondition
{
    /// <inheritdoc/>
    public override bool Holds(InstanceMetaData instance, IReadOnlySet<string> readable)
    {
        var text = Field switch
        {
            InstanceField.Id => instance.Id,
            InstanceField.Name => instance.Name,
            InstanceField.ClassificationId => instance.ClassificationId,
            _ => readable.Contains(instance.ClassificationId) ? instance.Properties.GetValueOrDefault(Key ?? string.Empty) : null,
        };

        if (text is null)
            return false;

        return Comparison == TextComparison.Is
            ? string.Equals(text, Value, StringComparison.Ordinal)
            : text.Contains(Value, StringComparison.Ordinal);
    }
}

/// <summary>Every one of the conditions holds.</summary>
/// <param name="Conditions">The conditions.</param>
public sealed record AllOf(IReadOnlyList<InstanceCondition> Conditions) : InstanceCondition
{
    /// <inheritdoc/>
    public override bool Holds(InstanceMetaData instance, IReadOnlySet<string> readable) =>
        Conditions.All(condition => condition.Holds(instance, readable));
}

/// <summary>At least one of the conditions holds.</summary>
/// <param name="Conditions">The conditions.</param>
public sealed record AnyOf(IReadOnlyList<InstanceCondition> Conditions) : InstanceCondition
{
    /// <inheritdoc/>
    public override bool Holds(InstanceMetaData instance, IReadOnlySet<string> readable) =>
        Conditions.Any(condition => condition.Holds(instance, readable));
}

/// <summary>The condition does not hold.</summary>
/// <param name="Condition">The condition.</param>
public sealed record NoneOf(InstanceCondition Condition) : InstanceCondition
{
    /// <inheritdoc/>
    public override bool Holds(InstanceMetaData instance, IReadOnlySet<string> readable) =>
        !Condition.Holds(instance, readable);
}
