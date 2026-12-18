// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Ontology.Projection;

namespace Gaeco.Instance.Api.Utilities.Provider;

/// <summary>
/// The relations the ontologies allow, read from the ontology projection
/// (<c>Gaeco.Ontology.Projection</c>) over all ontologies together.
/// </summary>
public interface IOntologyProvider
{
    /// <summary>
    /// The relations an instance of the class can take part in, as subject or object: the relations
    /// of the class and of its superclasses, multiplied out into single triples. The end the class
    /// takes is the class itself; the other end is expanded to itself and its subclasses, so that
    /// exact class matches find it. <c>owl:Thing</c> and <c>rdfs:Resource</c> count as superclasses of
    /// every class, as for the Event Router: a relation with one of them as domain or range ends at
    /// any class.
    /// </summary>
    /// <param name="classUri">The IRI of the class.</param>
    /// <param name="ct">A cancellation token.</param>
    Task<IReadOnlyList<OntologyTriple>> GetRelationsForClassAsync(string classUri, CancellationToken ct = default);

    /// <summary>
    /// Predicate IRI → display label of every predicate the ontologies declare. Cached until the
    /// projection changes, so graph reads can call it every time.
    /// </summary>
    /// <param name="ct">A cancellation token.</param>
    Task<IReadOnlyDictionary<string, string>> GetRelationLabelsAsync(CancellationToken ct = default);
}

/// <summary>
/// One relation the ontology allows: an instance of <paramref name="DomainUri"/> may point at an
/// instance of <paramref name="RangeUri"/> by <paramref name="PropertyUri"/>.
/// </summary>
/// <param name="DomainUri">The IRI of the subject's class.</param>
/// <param name="PropertyUri">The IRI of the predicate.</param>
/// <param name="RangeUri">The IRI of the object's class.</param>
/// <param name="Label">The display label of the predicate.</param>
public sealed record OntologyTriple(string DomainUri, string PropertyUri, string RangeUri, string Label);

/// <inheritdoc/>
public class OntologyProvider(
    IOntologyCatalog catalog,
    OntologyCache cache,
    ILogger<OntologyProvider> logger) : IOntologyProvider
{
    /// <summary>The classes every class belongs to.</summary>
    internal static readonly string[] Everything =
        ["http://www.w3.org/2002/07/owl#Thing", "http://www.w3.org/2000/01/rdf-schema#Resource"];

    /// <inheritdoc/>
    public async Task<IReadOnlyList<OntologyTriple>> GetRelationsForClassAsync(string classUri, CancellationToken ct = default)
    {
        var snapshot = await cache.GetAsync(catalog, ct);
        var hierarchy = snapshot.Hierarchy;

        var classAndSupers = hierarchy.GetSuperClasses(classUri).Prepend(classUri).Concat(Everything).ToHashSet(StringComparer.Ordinal);
        var relations = await catalog.GetRelationsOfClassesAsync(classAndSupers, ct);
        if (relations.Count == 0)
        {
            logger.LogWarning(
                "No relations found for class {ClassUri}. Verify the request sends the full class IRI the ontologies use.",
                classUri);
            return [];
        }

        var expanded = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        // owl:Thing stays as it is: it stands for any class, the client matches it to each.
        List<string> WithSubClasses(string uri)
        {
            if (!expanded.TryGetValue(uri, out var classes))
                expanded[uri] = classes = Everything.Contains(uri) ? [uri] : [uri, .. hierarchy.GetSubClasses(uri)];
            return classes;
        }

        var seen = new HashSet<(string, string, string)>();
        var triples = new List<OntologyTriple>();
        void Add(string domain, string property, string range, string label)
        {
            if (seen.Add((domain, property, range)))
                triples.Add(new OntologyTriple(domain, property, range, label));
        }

        // The matching end is the requested class only: expanding it to the subclasses of the
        // matching superclass would return the relations of every class below that superclass
        // (IfcProduct: every IFC class) as a cross product.
        foreach (var relation in relations)
        {
            var label = snapshot.LabelOf(relation.PropertyUri);
            if (relation.Subjects.Any(classAndSupers.Contains))
            {
                foreach (var obj in relation.Objects)
                {
                    foreach (var range in WithSubClasses(obj))
                        Add(classUri, relation.PropertyUri, range, label);
                }
            }
            if (relation.Objects.Any(classAndSupers.Contains))
            {
                foreach (var subject in relation.Subjects)
                {
                    foreach (var domain in WithSubClasses(subject))
                        Add(domain, relation.PropertyUri, classUri, label);
                }
            }
        }

        return triples;
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyDictionary<string, string>> GetRelationLabelsAsync(CancellationToken ct = default) =>
        (await cache.GetAsync(catalog, ct)).Labels;
}
