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
using Gaeco.Instance.Infrastructure.Repositories;

namespace Gaeco.Instance.Infrastructure.Tests.TestUtils;

/// <summary>Stages node states in the shape the tests write them.</summary>
internal static class StagingExtensions
{
    /// <summary>
    /// Stages the full state of a node the use case holds: the values given replace the stored ones,
    /// a <c>null</c> value is left out as the applier leaves out an explicitly empty value.
    /// </summary>
    public static InstanceMetaData StageNode(
        this GremlinInstanceRepository repository,
        InstanceMetaData? existing,
        string id,
        string classificationId,
        Guid useCaseId,
        string name,
        IReadOnlyDictionary<string, string?> values,
        string status = InstanceStatus.Active,
        long version = 1)
    {
        repository.StageMembership(useCaseId, id, holds: true);
        return repository.StageNode(existing, new InstanceMetaData
        {
            Id = id,
            Name = name,
            ClassificationId = classificationId,
            Properties = values.Where(entry => entry.Value is not null).ToDictionary(entry => entry.Key, entry => entry.Value!),
            Status = status,
            Version = version,
        });
    }

    /// <summary>Stages a relation the use case holds.</summary>
    public static void StageRelation(
        this GremlinInstanceRepository repository, Guid useCaseId, string subjectId, string objectId, string predicateUri)
    {
        repository.StageRelationMembership(useCaseId, subjectId, predicateUri, objectId, holds: true);
        repository.StageRelation(subjectId, objectId, predicateUri);
    }

    /// <summary>Creates an instance the use case holds, with a new ID, and returns the ID.</summary>
    public static async Task<string> CreateInstance(
        this GremlinInstanceRepository repository, Guid useCaseId, string name, string classificationId, Dictionary<string, string> data)
    {
        var id = Guid.NewGuid().ToString();
        await repository.CreateInstance(name, classificationId, data, id, useCaseId);
        return id;
    }

    /// <summary>Records that the use case holds relations drawn otherwise, e.g. with Gremlin.</summary>
    public static async Task Hold(this GremlinInstanceRepository repository, Guid useCaseId, params InstanceRelation[] relations)
    {
        foreach (var relation in relations)
            repository.StageRelationMembership(useCaseId, relation.SubjectId, relation.PredicateUri, relation.ObjectId, holds: true);
        await repository.FlushStaged();
    }
}
