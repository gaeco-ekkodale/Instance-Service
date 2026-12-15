// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Text.RegularExpressions;
using Gaeco.Instance.Api.Services;

namespace Gaeco.Instance.Api.Mapping;

/// <summary>
/// Condenses the metadata of an instance to its card. Which values show is decided for any
/// guideline alike: the first ones filled in, in the order of the classification, that read well on
/// a card - short, and not an identifier such as a GUID or an IFC GlobalId.
/// </summary>
public static partial class InstanceCardMapper
{
    /// <summary>The most values a card shows.</summary>
    public const int MaxValues = 3;

    /// <summary>Values longer than this do not fit a card.</summary>
    public const int MaxValueLength = 40;

    /// <summary>Maps the metadata of an instance to its card.</summary>
    public static Dto.InstanceCard ToCard(this InstanceMetadataResult source)
    {
        var properties = source.MetadataProperties.ToList();
        var filled = properties.Where(p => !string.IsNullOrWhiteSpace(p.Value)).ToList();
        var shown = new HashSet<string>();

        return new Dto.InstanceCard
        {
            Id = source.Metadata.Id,
            Filled = filled.Count,
            Total = properties.Count,
            Values = filled
                .Select(p => new Dto.InstanceCardValue { Name = p.Name, Value = p.Value.Trim() })
                .Where(v => v.Value.Length <= MaxValueLength && v.Value != source.Metadata.Name && !Identifier().IsMatch(v.Value) && shown.Add(v.Name))
                .Take(MaxValues)
                .ToList(),
        };
    }

    // A GUID, with or without dashes, or the 22 characters of an IFC GlobalId.
    [GeneratedRegex(@"^([0-9a-fA-F]{8}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{12}|[0-9A-Za-z_$]{22})$")]
    private static partial Regex Identifier();
}
