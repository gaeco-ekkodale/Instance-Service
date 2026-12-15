// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.Instance.Domain.Models.Navigation;

/// <summary>
/// An element being edited by one user in this service's client. Other users of the client may not
/// change it until the lock is released or <see cref="ExpiresAt"/> has passed; every change of its
/// holder moves <see cref="ExpiresAt"/> on. Other modules are not bound by it: their changes meet
/// the edit in the event router, which merges them.
/// </summary>
public class InstanceLock
{
    /// <summary>The locked element.</summary>
    public string InstanceId { get; set; } = string.Empty;

    /// <summary>The use case the element is edited in.</summary>
    public Guid UseCaseId { get; set; }

    /// <summary>The subject (<c>sub</c>) of the user holding the lock.</summary>
    public string UserId { get; set; } = string.Empty;

    /// <summary>The name of the user holding the lock, shown to others.</summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>When the lock was taken.</summary>
    public DateTimeOffset LockedAt { get; set; }

    /// <summary>When the lock ends unless its holder changes the element again.</summary>
    public DateTimeOffset ExpiresAt { get; set; }
}
