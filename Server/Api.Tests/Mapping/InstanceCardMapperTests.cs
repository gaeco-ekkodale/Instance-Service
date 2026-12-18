// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Api.Dto;
using Gaeco.Instance.Api.Mapping;
using Gaeco.Instance.Api.Services;
using Gaeco.Instance.Domain.Models;
using Shouldly;
using Xunit;

namespace Gaeco.Instance.Api.Tests.Mapping;

/// <summary>
/// A card shows the first values that read well, and how much of the instance is filled in.
/// </summary>
public class InstanceCardMapperTests
{
    private static InstanceMetadataResult Result(string name, params (string Name, string Value)[] properties) => new()
    {
        Metadata = new InstanceMetaData { Id = "i1", Name = name },
        MetadataProperties = properties.Select(p => new MetadataProperty { Name = p.Name, Value = p.Value }).ToList(),
    };

    [Fact]
    public void CountsWhatIsFilledIn()
    {
        var card = Result("RIVERSIDE", ("A", "1"), ("B", ""), ("C", "  "), ("D", "x")).ToCard();

        card.Id.ShouldBe("i1");
        card.Filled.ShouldBe(2);
        card.Total.ShouldBe(4);
    }

    [Fact]
    public void ShowsTheFirstThreeValues_InTheOrderOfTheClassification()
    {
        var card = Result("RIVERSIDE", ("Area", "120"), ("Empty", ""), ("Year", "1998"), ("City", "Bonn"), ("Owner", "Acme")).ToCard();

        card.Values.Select(v => $"{v.Name}={v.Value}").ShouldBe(["Area=120", "Year=1998", "City=Bonn"]);
    }

    [Fact]
    public void LeavesOutIdentifiers_LongValues_TheName_AndRepeatedNames()
    {
        var card = Result(
            "RIVERSIDE",
            ("Guid", "3f2504e0-4f89-11d3-9a0c-0305e82c3301"),
            ("GlobalId", "2O2Fr$t4X7Zf8NOew3FLOH"),
            ("Description", new string('x', InstanceCardMapper.MaxValueLength + 1)),
            ("Name", "RIVERSIDE"),
            ("City", " Bonn "),
            ("City", "Köln")).ToCard();

        card.Values.Select(v => $"{v.Name}={v.Value}").ShouldBe(["City=Bonn"]);
    }
}
