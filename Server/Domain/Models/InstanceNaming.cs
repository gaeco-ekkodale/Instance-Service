// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.Instance.Domain.Models;

/// <summary>
/// Picks the display name for the instance behind a node.
/// </summary>
/// <remarks>
/// A node event carries no label of its own - the message is deliberately small, and a name is a
/// presentation concern the producers do not send. So it is derived from what the node does carry:
/// <list type="number">
///   <item>the value of its own name property, if it has one;</item>
///   <item>otherwise the name of a node it turns out to be related to - an address is identified by
///   its building, not by anything in the address itself. That is applied when the relation is
///   drawn, because that is the first moment both ends are known;</item>
///   <item>otherwise <see cref="Fallback"/>.</item>
/// </list>
/// Provisional: this is a heuristic over property identifiers, not a guideline-backed rule. The
/// proper fix is for the guideline to say which property names a classification, at which point
/// this class goes away.
/// </remarks>
public static class InstanceNaming
{
    /// <summary>
    /// The last URI segment a property identifier must have to be read as the node's name.
    /// </summary>
    private const string NameSegment = "name";

    /// <summary>
    /// Used until a node has either a name property or a named node beside it.
    /// </summary>
    public const string Fallback = "Unnamed";

    /// <summary>
    /// The name a node gives itself, or <c>null</c> when its values contain none.
    /// </summary>
    /// <param name="properties">The node's values, keyed by guideline property identifier.</param>
    public static string? FromProperties(IReadOnlyDictionary<string, string?>? properties)
    {
        if (properties is not { Count: > 0 })
            return null;

        // Ordered, so a node that somehow carries two matching properties is named the same way on
        // every import.
        foreach (var property in properties.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            if (!string.IsNullOrWhiteSpace(property.Value) && IsNameProperty(property.Key))
                return property.Value.Trim();
        }

        return null;
    }

    /// <summary>
    /// Whether the stored values of a node hold a name of its own, as <see cref="FromProperties"/>
    /// would read it.
    /// </summary>
    /// <param name="properties">The stored values, keyed by guideline property identifier.</param>
    public static bool HasOwnName(IReadOnlyDictionary<string, string> properties) =>
        properties.Any(property => !string.IsNullOrWhiteSpace(property.Value) && IsNameProperty(property.Key));

    /// <summary>
    /// Whether <paramref name="name"/> is a stand-in rather than a name, and may therefore be
    /// replaced by one borrowed from a related node.
    /// </summary>
    /// <remarks>
    /// Only ever replaces a stand-in, so a borrowed name is never itself borrowed and two unnamed
    /// nodes pointing at each other cannot pass a name back and forth.
    /// </remarks>
    public static bool IsPlaceholder(string? name) =>
        string.IsNullOrWhiteSpace(name) || name == Fallback;

    /// <summary>
    /// Whether a property identifier names the classification it belongs to.
    /// </summary>
    /// <remarks>
    /// Matched on the identifier's last segment rather than on the whole string, because the
    /// identifier is a URI: the property is <c>.../Building/Name</c>, never plain <c>Name</c>.
    /// The segment has to equal "name" and not merely contain it, which is what keeps
    /// <c>.../Address/StreetName</c> from being read as the address's name - an address is meant
    /// to fall through to its building here.
    /// </remarks>
    public static bool IsNameProperty(string propertyIdentifier)
    {
        if (string.IsNullOrEmpty(propertyIdentifier))
            return false;

        var lastSeparator = propertyIdentifier.LastIndexOf('/');
        var segment = lastSeparator < 0
            ? propertyIdentifier
            : propertyIdentifier[(lastSeparator + 1)..];

        return segment.Equals(NameSegment, StringComparison.OrdinalIgnoreCase);
    }
}
