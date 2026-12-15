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

namespace Gaeco.Instance.Domain.Repositories;

/// <summary>The deleted use cases: those still to clean up, and those cleaned up already.</summary>
public interface IDeletedUseCaseStore
{
    /// <summary>Records a deleted use case, to be cleaned up; recording it again changes nothing.</summary>
    Task Add(Guid useCaseId, CancellationToken ct = default);

    /// <summary>The use cases still to clean up, oldest first.</summary>
    Task<IReadOnlyList<DeletedUseCase>> List(CancellationToken ct = default);

    /// <summary>Every deleted use case, cleaned up or not.</summary>
    Task<IReadOnlySet<Guid>> Deleted(CancellationToken ct = default);

    /// <summary>Marks a use case as cleaned up once none of its nodes and relations is left.</summary>
    Task MarkCleaned(Guid useCaseId, CancellationToken ct = default);

    /// <summary>Forgets a use case, e.g. one that exists again.</summary>
    Task Remove(Guid useCaseId, CancellationToken ct = default);
}
