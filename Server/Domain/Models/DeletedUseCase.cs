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
/// A use case that was deleted. Its nodes and relations are removed in steps, which go on after a
/// restart; afterwards the record stays, so that a late message of its state topic is passed over.
/// </summary>
public class DeletedUseCase
{
    /// <summary>The use case ID, as the instances name it.</summary>
    public Guid UseCaseId { get; set; }

    /// <summary>When the deletion of the use case arrived.</summary>
    public DateTimeOffset Since { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>When the last of its nodes and relations was removed; <c>null</c> while some are left.</summary>
    public DateTimeOffset? CleanedAt { get; set; }
}
