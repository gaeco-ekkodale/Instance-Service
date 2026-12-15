// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.Instance.Api.Dto;

/// <summary>
/// A use case the caller can work in.
/// </summary>
public class UseCase
{
    /// <summary>The id of the use case.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>The name of the use case.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The description of the use case, null if it has none.</summary>
    public string? Description { get; set; }
}
