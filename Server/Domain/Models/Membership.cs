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
/// A node the state topic of a use case holds. The node exists once; it is part of every use case
/// whose topic delivered it, and is deleted when the last of them sends its tombstone.
/// </summary>
public class InstanceMembership
{
    /// <summary>The use case whose topic delivered the node.</summary>
    public Guid UseCaseId { get; set; }

    /// <summary>The ID of the node.</summary>
    public string InstanceId { get; set; } = string.Empty;

    /// <summary>
    /// The generation of the use case's read in which its topic last delivered the node; a rebuild
    /// lets go of what keeps an older one.
    /// </summary>
    public long Generation { get; set; }
}

/// <summary>
/// A relation the state topic of a use case holds. The edge exists once, while any use case holds
/// it and both its ends are active.
/// </summary>
public class RelationMembership
{
    /// <summary>The use case whose topic delivered the relation.</summary>
    public Guid UseCaseId { get; set; }

    /// <summary>The ID of the subject.</summary>
    public string SubjectId { get; set; } = string.Empty;

    /// <summary>The predicate URI, the type of the edge.</summary>
    public string PredicateUri { get; set; } = string.Empty;

    /// <summary>The ID of the object.</summary>
    public string ObjectId { get; set; } = string.Empty;

    /// <summary>
    /// The generation of the use case's read in which its topic last delivered the relation; a
    /// rebuild lets go of what keeps an older one.
    /// </summary>
    public long Generation { get; set; }
}
