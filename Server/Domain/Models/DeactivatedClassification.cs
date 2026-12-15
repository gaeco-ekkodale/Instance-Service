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
/// A classification that no guideline defines any more. Its instances are kept, but hidden and no
/// longer announced, until a guideline defines it again or an admin purges them.
/// </summary>
public class DeactivatedClassification
{
    /// <summary>The classification identifier, as the instances name it.</summary>
    public string Identifier { get; set; } = string.Empty;

    /// <summary>When the guideline projection, caught up, no longer defined it.</summary>
    public DateTimeOffset Since { get; set; } = DateTimeOffset.UtcNow;
}
