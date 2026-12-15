// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Guideline.Contracts;
using Gaeco.Instance.Api.Services;
using Gaeco.Instance.Api.Tests.TestData;
using Gaeco.Instance.Api.Utilities;
using Gaeco.Instance.Api.Utilities.Provider;
using Gaeco.Instance.Infrastructure;
using Gaeco.Instance.Infrastructure.Exceptions;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Enums;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Shouldly;

namespace Gaeco.Instance.Api.Tests.Services;

/// <summary>
/// The metadata of one or several instances: their stored values, resolved against the
/// classification and reduced to what the caller may read.
/// </summary>
public sealed class InstanceMetadataServiceTests : IDisposable
{
    private static readonly Guid UseCase = Guid.Parse("6f1c0000-0000-0000-0000-00000000000a");
    private const string PropertyName = "TestProperty";
    // The key values are stored under: the property identifier, not its display name.
    private const string PropertyIdentifier = "https://example.org/property/TestProperty";
    private const string PropertyValue = "TestPropertyValue";

    private readonly InstanceServiceDbContext _context = new(new DbContextOptionsBuilder<InstanceServiceDbContext>()
        .UseInMemoryDatabase($"instance-metadata-{Guid.NewGuid()}")
        .Options);

    private readonly IAccessRightsProvider _accessRightsProvider = Substitute.For<IAccessRightsProvider>();
    private readonly IGuidelineReconstructionService _reconstruction = Substitute.For<IGuidelineReconstructionService>();
    private readonly IUserGroupProvider _userGroupProvider = Substitute.For<IUserGroupProvider>();
    private readonly IAccessRightHelper _accessRightHelper = Substitute.For<IAccessRightHelper>();

    private readonly InstanceMetadataService _service;

    public InstanceMetadataServiceTests()
    {
        _service = new InstanceMetadataService(_context, _accessRightsProvider, _accessRightHelper, _userGroupProvider, _reconstruction);

        _reconstruction.GetClassificationAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((ClassificationContent?)null);
        _accessRightsProvider.ReturnsRights(new List<AccessRight>());
        _userGroupProvider.GetUserGroupIdsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new List<string>());
        AllowReading(true);
        _accessRightHelper.GetFilteredAccessRights(Arg.Any<string>(), Arg.Any<List<string>>(), Arg.Any<IEnumerable<AccessRight>>(), Arg.Any<Guid>()).Returns(new List<AccessRight>());
    }

    public void Dispose() => _context.Dispose();

    // ── One instance ─────────────────────────────────────────────────────────

    [Fact]
    public async Task OneInstance_IsReturned_WithItsMetadata()
    {
        await StoreAsync("valid_instance_id");

        var result = await _service.GetMetadataAsync(UseCase, "valid_instance_id", "");

        result.Metadata.Id.ShouldBe("valid_instance_id");
        result.MetadataProperties.ShouldBeEmpty();
        result.ClassificationName.ShouldBe("");
    }

    [Fact]
    public async Task OneInstance_TheCallerMayNotRead_IsRefused()
    {
        AllowReading(false);
        await StoreAsync("valid_instance_id");

        var act = () => _service.GetMetadataAsync(UseCase, "valid_instance_id", "");

        await act.ShouldThrowAsync<UnauthorizedAccessException>();
    }

    [Fact]
    public async Task OneInstance_WithoutMetadata_IsNotFound()
    {
        var act = () => _service.GetMetadataAsync(UseCase, "invalid_instance_id", "");

        var exception = await act.ShouldThrowAsync<NotFoundException>();
        exception.Message.ShouldBe("Entity of type InstanceMetaData with id invalid_instance_id not found");
    }

    [Theory]
    [InlineData(PropertyRight.Read, true)]
    [InlineData(PropertyRight.Write, false)]
    public async Task OneInstance_HasItsStoredValue_ReadOnlyByRight(PropertyRight right, bool isReadOnly)
    {
        ClassificationWithTheProperty(right);
        await StoreAsync("valid_instance_id", new Dictionary<string, string> { [PropertyIdentifier] = PropertyValue });

        var result = await _service.GetMetadataAsync(UseCase, "valid_instance_id", "");

        var property = result.MetadataProperties.Where(p => p.Name == PropertyName).SingleOrDefault();
        property.ShouldNotBeNull();
        property.IsReadOnly.ShouldBe(isReadOnly);
        property.Value.ShouldBe(PropertyValue);
    }

    // ── Several instances ────────────────────────────────────────────────────

    [Fact]
    public async Task SeveralInstances_AreReturned_WithTheirMetadata()
    {
        string[] ids = ["valid_instance_id_1", "valid_instance_id_2", "valid_instance_id_3"];
        foreach (var id in ids)
            await StoreAsync(id);

        var results = await _service.GetMetadataAsync(UseCase, ids, "");

        foreach (var id in ids)
        {
            var result = results.Where(instance => instance.Metadata.Id == id).SingleOrDefault();
            result.ShouldNotBeNull();
            result.MetadataProperties.ShouldBeEmpty();
            result.ClassificationName.ShouldBe("");
        }
    }

    [Fact]
    public async Task SeveralInstances_KeepTheAskedOrder_AndTheirClassificationIsLookedUpOnce()
    {
        string[] ids = ["c", "a", "b"];
        foreach (var id in ids)
            await StoreAsync(id);

        var results = await _service.GetMetadataAsync(UseCase, ids, "");

        results.Select(result => result.Metadata.Id).ShouldBe(ids);
        await _reconstruction.Received(1).GetClassificationAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        _accessRightHelper.Received(1).CanGetMetadata(
            Arg.Any<string>(), Arg.Any<List<string>>(), Arg.Any<IEnumerable<AccessRight>>(), Arg.Any<Guid>());
    }

    [Fact]
    public async Task SeveralInstances_TheCallerMayNotRead_AreLeftOut()
    {
        AllowReading(false);
        string[] ids = ["valid_instance_id_1", "valid_instance_id_2", "valid_instance_id_3"];
        foreach (var id in ids)
            await StoreAsync(id);

        var results = await _service.GetMetadataAsync(UseCase, ids, "");

        results.ShouldBeEmpty();
    }

    [Fact]
    public async Task SeveralInstances_WithoutMetadata_AreLeftOut()
    {
        var results = await _service.GetMetadataAsync(UseCase, ["invalid_instance_id_1", "invalid_instance_id_2"], "");

        results.ShouldBeEmpty();
    }

    [Fact]
    public async Task SeveralInstances_OnlySomeWithMetadata_AreAPartialResult()
    {
        await StoreAsync("valid_instance_id_1");

        var results = await _service.GetMetadataAsync(UseCase, ["valid_instance_id_1", "invalid_instance_id_2"], "");

        results.ShouldHaveSingleItem().Metadata.Id.ShouldBe("valid_instance_id_1");
    }

    [Theory]
    [InlineData(PropertyRight.Read, true)]
    [InlineData(PropertyRight.Write, false)]
    public async Task SeveralInstances_HaveTheirStoredValues_ReadOnlyByRight(PropertyRight right, bool isReadOnly)
    {
        ClassificationWithTheProperty(right);
        string[] ids = ["instance_id_1", "instance_id_2"];
        foreach (var id in ids)
            await StoreAsync(id, new Dictionary<string, string> { [PropertyIdentifier] = PropertyValue });

        var results = await _service.GetMetadataAsync(UseCase, ids, "");

        results.Count.ShouldBe(2);
        foreach (var result in results)
        {
            var property = result.MetadataProperties.Where(p => p.Name == PropertyName).SingleOrDefault();
            property.ShouldNotBeNull();
            property.IsReadOnly.ShouldBe(isReadOnly);
            property.Value.ShouldBe(PropertyValue);
        }
    }

    // ── What a property looks like ───────────────────────────────────────────

    [Fact]
    public async Task EveryKindOfProperty_HasItsApiPropertyType_StorageType_EnumValues_AndBounds()
    {
        _reconstruction.GetClassificationAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(GuidelineContents.EveryKind("building"));
        GrantEveryProperty(PropertyRight.Write);
        await StoreAsync("instance_id");

        var result = await _service.GetMetadataAsync(UseCase, "instance_id", "");

        var properties = result.MetadataProperties.ToDictionary(p => p.Name);
        // The classification property without property has nothing to show.
        properties.Keys.ShouldBe(["Status", "Material", "Height", "Width", "Zone", "Level", "Future"]);

        properties["Status"].PropertyType.ShouldBe("PropertyEnum");
        properties["Material"].PropertyType.ShouldBe("PropertyEnum");
        properties["Height"].PropertyType.ShouldBe("PropertySimple");
        properties["Width"].PropertyType.ShouldBe("PropertySimple");
        properties["Zone"].PropertyType.ShouldBe("PropertyTree");
        properties["Level"].PropertyType.ShouldBe("PropertySuperEnum");
        // A kind the service does not know yet is offered as a plain value.
        properties["Future"].PropertyType.ShouldBe("PropertySimple");

        properties["Height"].StorageType.ShouldBe(StorageType.Real);
        properties["Width"].StorageType.ShouldBe(StorageType.Integer);
        properties["Zone"].StorageType.ShouldBe(StorageType.Date);
        properties["Future"].StorageType.ShouldBe(StorageType.Boolean);
        // "Decimal" is no storage type; the value can still be entered as text.
        properties["Level"].StorageType.ShouldBe(StorageType.String);

        // All items, the preselection of the assignment notwithstanding.
        properties["Status"].EnumValues.Select(v => (v.Id, v.Name)).ShouldBe([("de", "Neu"), ("en", "New"), ("de", "Alt")]);
        properties["Zone"].EnumValues.ShouldBeEmpty();

        // The simple assignment's bounds as a whole; else the simple property's; never an unknown kind's.
        (properties["Height"].Min, properties["Height"].Max).ShouldBe((null, "50"));
        (properties["Width"].Min, properties["Width"].Max).ShouldBe(("1", "9"));
        (properties["Future"].Min, properties["Future"].Max).ShouldBe((null, null));
        (properties["Status"].Min, properties["Status"].Max).ShouldBe((null, null));

        properties["Height"].PropertySetName.ShouldBe("Dimensions");
        properties["Width"].PropertySetName.ShouldBe("");
    }

    [Fact]
    public async Task AnEnumItemWithoutValues_ContributesNoEnumValues()
    {
        var classification = GuidelineContents.EveryKind("building");
        var status = classification.Properties![0];
        var withoutValues = status with
        {
            Property = status.Property! with { Enums = [new EnumItemContent { Id = "e-empty" }, status.Property.Enums![1]] }
        };
        _reconstruction.GetClassificationAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(classification with { Properties = [withoutValues] });
        GrantEveryProperty(PropertyRight.Write);
        await StoreAsync("instance_id");

        var result = await _service.GetMetadataAsync(UseCase, "instance_id", "");

        result.MetadataProperties.Single().EnumValues.Select(v => (v.Id, v.Name)).ShouldBe([("de", "Alt")]);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    /// <summary>The caller has <paramref name="right"/> on whatever property it asks for.</summary>
    private void GrantEveryProperty(PropertyRight right) =>
        _accessRightHelper
            .FilterSingleAccessRight(
                Arg.Any<ClassificationPropertyContent>(),
                Arg.Any<IEnumerable<AccessRight>>(),
                Arg.Any<string>(), Arg.Any<Guid>(),
                Arg.Any<List<string>>())
            .Returns(call => new AccessRight
            {
                PropertyIdentifier = call.Arg<ClassificationPropertyContent>().Property?.Identifier,
                Right = right
            });

    private void AllowReading(bool allowed) =>
        _accessRightHelper
            .CanGetMetadata(Arg.Any<string>(), Arg.Any<List<string>>(), Arg.Any<IEnumerable<AccessRight>>(), Arg.Any<Guid>())
            .Returns(allowed);

    /// <summary>Every instance is of a classification with one property the caller has <paramref name="right"/> on.</summary>
    private void ClassificationWithTheProperty(PropertyRight right)
    {
        var classification = new ClassificationContent
        {
            Identifier = "classification",
            Name = "Classification",
            Properties =
            [
                new ClassificationPropertyContent
                {
                    Identifier = "classification-property",
                    Property = new PropertyContent { Identifier = PropertyIdentifier, Name = PropertyName }
                }
            ]
        };
        _reconstruction.GetClassificationAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(classification);

        _accessRightHelper
            .FilterSingleAccessRight(
                Arg.Any<ClassificationPropertyContent>(),
                Arg.Any<IEnumerable<AccessRight>>(),
                Arg.Any<string>(), Arg.Any<Guid>(),
                Arg.Any<List<string>>())
            .Returns(new AccessRight { PropertyIdentifier = PropertyIdentifier, Right = right });
    }

    /// <summary>Stores an instance <see cref="UseCase"/> holds.</summary>
    private async Task StoreAsync(string id, Dictionary<string, string>? properties = null)
    {
        _context.InstanceMetadata.Add(new InstanceMetaData { Id = id, Properties = properties ?? [] });
        _context.InstanceMemberships.Add(new InstanceMembership { InstanceId = id, UseCaseId = UseCase });
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }
}
