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

/// <summary>The relations to remove and to create, saved together.</summary>
public class RelationChanges
{
    /// <summary>The relations to remove.</summary>
    public List<CreateRelation> Remove { get; set; } = [];

    /// <summary>The relations to create.</summary>
    public List<CreateRelation> Create { get; set; } = [];
}
