// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Shouldly;
using Gaeco.Instance.Domain.Models;

namespace Gaeco.Instance.Api.Tests.Utilities;

/// <summary>
/// The rule that turns a node's values into a display name. Borrowing a name across a relation is
/// not tested here - it happens when the edge is drawn, and is covered by
/// <see cref="GraphEventApplierTests"/>.
/// </summary>
public class InstanceNamingTests
{
    private const string BuildingName = "https://ibpdi.org/ontology/2.0/Building/Name";
    private const string BuildingCode = "https://ibpdi.org/ontology/2.0/Building/BuildingCode";
    private const string AddressName = "https://ibpdi.org/ontology/2.0/Address/Name";
    private const string StreetName = "https://ibpdi.org/ontology/2.0/Address/StreetName";
    private const string City = "https://ibpdi.org/ontology/2.0/Address/City";

    [Fact]
    public void FromProperties_WithANameProperty_UsesItsValue()
    {
        // Arrange
        var properties = Values((BuildingName, "RIVERSIDE"), (BuildingCode, "1000000001"));

        // Act
        var name = InstanceNaming.FromProperties(properties);

        // Assert
        name.ShouldBe("RIVERSIDE");
    }

    [Fact]
    public void FromProperties_WithAPropertyThatMerelyContainsName_DoesNotReadItAsTheName()
    {
        // StreetName would otherwise name every address after its street, and the building it
        // belongs to would never be reached. Only a property whose last segment *is* Name counts.
        // Arrange
        var properties = Values((StreetName, "Bergstraße"), (City, "München"));

        // Act
        var name = InstanceNaming.FromProperties(properties);

        // Assert
        name.ShouldBeNull();
    }

    [Fact]
    public void FromProperties_WithAnEmptyNameValue_DoesNotUseIt()
    {
        // An empty cell in the name column would otherwise leave the instance named after nothing
        // rather than falling through to what it hangs off.
        // Arrange
        var properties = Values((AddressName, "   "), (City, "München"));

        // Act
        var name = InstanceNaming.FromProperties(properties);

        // Assert
        name.ShouldBeNull();
    }

    [Fact]
    public void FromProperties_WithARemovedNameValue_DoesNotUseIt()
    {
        // A null value is the instruction to remove the property, not a name of its own.
        // Arrange
        var properties = new Dictionary<string, string?> { [AddressName] = null, [City] = "München" };

        // Act
        var name = InstanceNaming.FromProperties(properties);

        // Assert
        name.ShouldBeNull();
    }

    [Fact]
    public void FromProperties_TrimsTheValue()
    {
        // Act
        var name = InstanceNaming.FromProperties(Values((BuildingName, "  RIVERSIDE  ")));

        // Assert
        name.ShouldBe("RIVERSIDE");
    }

    [Fact]
    public void FromProperties_WithNoValues_ReturnsNothing()
    {
        // Act & Assert
        InstanceNaming.FromProperties(null).ShouldBeNull();
        InstanceNaming.FromProperties(new Dictionary<string, string?>()).ShouldBeNull();
    }

    [Fact]
    public void FromProperties_WithTwoNameProperties_PicksTheSameOneEveryTime()
    {
        // Ordered by identifier rather than by dictionary order, so a node that somehow carries two
        // matching properties is named the same way on every import.
        // Arrange
        var first = new Dictionary<string, string?>
        {
            [AddressName] = "Bergstraße",
            [BuildingName] = "RIVERSIDE",
        };
        var second = new Dictionary<string, string?>
        {
            [BuildingName] = "RIVERSIDE",
            [AddressName] = "Bergstraße",
        };

        // Act & Assert
        InstanceNaming.FromProperties(first).ShouldBe(InstanceNaming.FromProperties(second));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(InstanceNaming.Fallback)]
    public void IsPlaceholder_WithAStandIn_IsTrue(string? name)
    {
        // Act & Assert
        InstanceNaming.IsPlaceholder(name).ShouldBeTrue();
    }

    [Fact]
    public void IsPlaceholder_WithARealName_IsFalse()
    {
        // Act & Assert
        InstanceNaming.IsPlaceholder("RIVERSIDE").ShouldBeFalse();
    }

    [Fact]
    public void HasOwnName_WithAFilledNameValue_IsTrue()
    {
        // Act & Assert
        InstanceNaming.HasOwnName(new Dictionary<string, string> { [BuildingName] = "RIVERSIDE", [BuildingCode] = "B1" }).ShouldBeTrue();
    }

    [Fact]
    public void HasOwnName_WithoutANameValue_IsFalse()
    {
        // Act & Assert: an empty name value and a name-like property of another meaning are no name.
        InstanceNaming.HasOwnName(new Dictionary<string, string> { [BuildingName] = " ", [StreetName] = "Main St" }).ShouldBeFalse();
    }

    private static Dictionary<string, string?> Values(params (string Key, string Value)[] properties) =>
        properties.ToDictionary(property => property.Key, property => (string?)property.Value);
}
