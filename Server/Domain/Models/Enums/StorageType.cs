// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.Instance.Domain.Models.Enums;

/// <summary>
/// The storage type of a property, i.e. what kind of value it holds.
/// </summary>
/// <remarks>
/// Parsed from <c>PropertyContent.StorageType</c>. The API sends the name and clients switch on it,
/// so names and values must not change.
/// </remarks>
public enum StorageType
{
    Boolean = 0,
    Character = 1,
    Integer = 2,
    Real = 3,
    String = 4,
    Time = 5,
    Date = 6,
}
