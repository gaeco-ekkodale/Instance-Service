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
/// What the card of an instance shows besides its name and class: a few of its values and how much
/// of it is filled in, as far as the caller may read it.
/// </summary>
public class InstanceCard
{
    /// <summary>The id of the instance.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>The properties the caller may read that hold a value.</summary>
    public int Filled { get; set; }

    /// <summary>The properties the caller may read.</summary>
    public int Total { get; set; }

    /// <summary>At most <see cref="Mapping.InstanceCardMapper.MaxValues"/> values to show, in the order of the classification.</summary>
    public List<InstanceCardValue> Values { get; set; } = [];
}

/// <summary>A value on the card of an instance.</summary>
public class InstanceCardValue
{
    /// <summary>The name of the property.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The value, as stored.</summary>
    public string Value { get; set; } = string.Empty;
}
