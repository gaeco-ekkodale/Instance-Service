// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Projection;
using Gaeco.Guideline.Projection;
using Gaeco.Ontology.Projection;
using Gaeco.UseCase.Projection;
using Gaeco.Instance.Api.Dto;
using Gaeco.Instance.Api.Messaging;

namespace Gaeco.Instance.Api.Services;

/// <summary>The progress of every event stream the service consumes, and of its outbox.</summary>
public class ConsumptionProgress(
    IGuidelineProjectionProgress guidelines,
    IOntologyProjectionProgress ontologies,
    IAccessProjectionProgress accessRights,
    IUseCaseProjectionProgress useCases,
    GraphChangesProgress graphChanges,
    GraphOutboxProgress graphOutbox)
{
    /// <summary>
    /// Raised after a stream changed, on the thread that changed it: a handler returns at once and does
    /// not throw.
    /// </summary>
    public event EventHandler? Changed
    {
        add
        {
            guidelines.Changed += value;
            ontologies.Changed += value;
            accessRights.Changed += value;
            useCases.Changed += value;
            graphChanges.Changed += value;
            graphOutbox.Changed += value;
        }
        remove
        {
            guidelines.Changed -= value;
            ontologies.Changed -= value;
            accessRights.Changed -= value;
            useCases.Changed -= value;
            graphChanges.Changed -= value;
            graphOutbox.Changed -= value;
        }
    }

    /// <summary>The current state of each stream.</summary>
    public IReadOnlyList<ConsumptionProgressDTO> Snapshot()
    {
        var guideline = guidelines.Current;
        var ontology = ontologies.Current;
        var access = accessRights.Current;
        var useCase = useCases.Current;
        var graph = graphChanges.Current;
        var outbox = graphOutbox.Current;
        return
        [
            Reading("guidelines", guideline.Pending, guideline.Rebuilding, guideline.Topics.Values.Sum(t => t.Position)),
            Reading("ontologies", ontology.Pending, ontology.Rebuilding, ontology.Topics.Values.Sum(t => t.Position)),
            Reading("accessRights", access.Pending, access.Rebuilding, access.Topics.Values.Sum(t => t.Position)),
            Reading("useCases", useCase.Pending, useCase.Rebuilding, useCase.Topics.Values.Sum(t => t.Position)),
            // Named by its use case while only one is not caught up.
            Reading("graphChanges", graph.Pending, graph.Rebuilding,
                graph.UseCases.Values.Sum(useCase => useCase.Position),
                graph.UseCases.Where(useCase => !useCase.Value.CaughtUp).Select(useCase => useCase.Key).Take(2).ToList() is [var single] ? single.ToString("D") : null),
            new("graphOutbox", outbox.Pending, outbox.Sent, SubjectId: null, outbox.Retrying),
        ];
    }

    /// <summary>
    /// A reader that rebuilds in place (mark and sweep): what is pending, whether it reads its topic
    /// again, and its read position as <c>Applied</c>, which changes whenever it applied something.
    /// </summary>
    private static ConsumptionProgressDTO Reading(string source, long pending, bool rebuilding, long position, string? subjectId = null) =>
        new(source, pending, Applied: position, subjectId, Retrying: false, Rereading: rebuilding);
}
