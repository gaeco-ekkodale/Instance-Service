// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Graph;
using Gaeco.Instance.Domain.Repositories;
using NSubstitute;

namespace Gaeco.Instance.Api.Tests.TestData;

using Instance = Gaeco.Instance.Domain.Models.Instance;

/// <summary>
/// Lets a substitute <see cref="IInstanceRepository"/> answer graph reads from a fixed set of
/// instances, filtered by classification (and ID) the way the Gremlin repository filters the graph;
/// the use case holds every instance.
/// </summary>
public static class InstanceRepositoryStubs
{
    /// <summary>Answers every read of the graph of <paramref name="repository"/> from <paramref name="instances"/>.</summary>
    /// <param name="repository">The substitute.</param>
    /// <param name="instances">The instances the graph holds, with their relations.</param>
    /// <param name="values">The stored values by instance, which conditions of a filtered graph read; the properties of the instances without.</param>
    public static void ReturnsGraph(
        this IInstanceRepository repository, IEnumerable<Instance> instances, IReadOnlyDictionary<string, Dictionary<string, string>>? values = null)
    {
        var all = instances.ToList();

        repository.GetPredicates(Arg.Any<CancellationToken>())
            .Returns(_ => (IReadOnlyList<string>)all.SelectMany(instance => instance.Relations).Select(relation => relation.PredicateUri).Distinct().ToList());

        repository.GetRelationCandidates(Arg.Any<Guid>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<RelationCandidateQuery>(), Arg.Any<CancellationToken>())
            .Returns(call => CandidatesOf(all, values, call.ArgAt<IReadOnlyCollection<string>>(1), call.ArgAt<RelationCandidateQuery>(2)));

        repository.GetInstances(Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(_ => (IEnumerable<Instance>)all);

        repository.GetInstances(Arg.Any<Guid>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var classifications = call.ArgAt<IReadOnlyCollection<string>>(1);
                return (IEnumerable<Instance>)all.Where(instance => classifications.Contains(instance.ClassificationId)).ToList();
            });

        repository.GetGraph(Arg.Any<Guid>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var classifications = call.ArgAt<IReadOnlyCollection<string>>(1);
                return PartOf(all, instance => classifications.Contains(instance.ClassificationId));
            });

        repository.GetGraphPart(Arg.Any<Guid>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var ids = call.ArgAt<IReadOnlyCollection<string>>(1);
                var classifications = call.ArgAt<IReadOnlyCollection<string>>(2);
                return PartOf(all, instance => ids.Contains(instance.Id) && classifications.Contains(instance.ClassificationId));
            });
    }

    /// <summary>
    /// What <see cref="IInstanceRepository.GetRelationCandidates"/> reads: the relations the instances
    /// of the classifications carry, as the whole graph hands them, narrowed by the query, with
    /// copies of the ends among those instances, without values.
    /// </summary>
    public static GraphPart CandidatesOf(
        List<Instance> all, IReadOnlyDictionary<string, Dictionary<string, string>>? values, IReadOnlyCollection<string> classificationIds, RelationCandidateQuery query)
    {
        var read = all.Where(instance => classificationIds.Contains(instance.ClassificationId)).ToDictionary(instance => instance.Id);

        bool Meets(string id, InstanceCondition? condition)
        {
            if (condition is null)
                return true;
            if (!read.TryGetValue(id, out var instance))
                return false;

            return condition.Holds(new InstanceMetaData
            {
                Id = instance.Id,
                Name = instance.Name,
                ClassificationId = instance.ClassificationId,
                Properties = values is null ? instance.Properties : values.GetValueOrDefault(instance.Id) ?? [],
            }, query.ReadableClassifications);
        }

        var relations = read.Values.SelectMany(instance => instance.Relations).Distinct()
            .Where(relation => read.ContainsKey(relation.SubjectId) || read.ContainsKey(relation.ObjectId))
            .Where(relation => query.Predicates is null || query.Predicates.Contains(relation.PredicateUri))
            .Where(relation => Meets(relation.SubjectId, query.Subject) && Meets(relation.ObjectId, query.Object))
            .ToList();

        var instances = relations
            .SelectMany(relation => new[] { relation.SubjectId, relation.ObjectId })
            .Distinct()
            .Where(read.ContainsKey)
            .Select(id => read[id])
            .Select(instance => new Instance { Id = instance.Id, Name = instance.Name, ClassificationId = instance.ClassificationId, Version = instance.Version, Status = instance.Status })
            .ToList();

        return new GraphPart(instances, relations);
    }

    /// <summary>The selected instances with every relation of the graph that touches them, each once.</summary>
    private static GraphPart PartOf(List<Instance> all, Func<Instance, bool> selected)
    {
        var instances = all.Where(selected).ToList();
        var ids = instances.Select(instance => instance.Id).ToHashSet();
        var relations = all.SelectMany(instance => instance.Relations).Distinct()
            .Where(relation => ids.Contains(relation.SubjectId) || ids.Contains(relation.ObjectId))
            .ToList();

        return new GraphPart(instances, relations);
    }
}
