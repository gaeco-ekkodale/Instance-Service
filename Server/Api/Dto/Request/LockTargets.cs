// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.Instance.Api.Dto.Request;

/// <summary>The elements a lock request is about.</summary>
public class LockTargets
{
    /// <summary>The elements.</summary>
    public List<string> InstanceIds { get; set; } = [];

    /// <summary>On release: also the locks of others; for admins only.</summary>
    public bool Force { get; set; }
}
