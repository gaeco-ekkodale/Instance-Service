// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Graph.Contracts;

namespace Gaeco.Instance.Api.Utilities.Interfaces;

/// <summary>
/// Tells the clients of a use case that the event router applied a batch of another module, e.g. an import.
/// </summary>
public interface IBatchAppliedNotifier
{
    /// <summary>
    /// Announces the batch, without blocking. A batch of this service, one applied long ago and read
    /// again, and one of unknown age are not announced.
    /// </summary>
    /// <param name="useCaseId">The use case of the batch.</param>
    /// <param name="batch">The batch as the router published it.</param>
    /// <param name="appliedAt">When the router applied it: the <c>ce_time</c> header.</param>
    void NotifyApplied(Guid useCaseId, BatchApplied batch, DateTimeOffset? appliedAt);
}
