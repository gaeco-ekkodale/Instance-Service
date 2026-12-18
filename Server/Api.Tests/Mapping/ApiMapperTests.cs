// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Api.Mapping;
using Gaeco.Instance.Api.Services;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Enums;
using Shouldly;
using Xunit;

namespace Gaeco.Instance.Api.Tests.Mapping;

/// <summary>
/// The source generated mappings behave like the AutoMapper profiles they replace.
/// </summary>
public class ApiMapperTests
{
    [Fact]
    public void CreateInstance_MapsAllFields()
    {
        var dto = new Dto.Request.CreateInstance
        {
            Name = "RIVERSIDE",
            ClassificationId = "https://ibpdi.datacat.org/class/Building",
            Properties = new Dictionary<string, string> { ["p1"] = "v1" },
            Relation = new Dto.Request.CreateInstance.CreateInstanceWithRelation
            {
                PredicateUri = "https://ibpdi.org/ontology/2.0/hasAddress",
                InstanceId = "other",
                Direction = Direction.To
            }
        };

        var command = dto.ToCommand();

        command.Name.ShouldBe("RIVERSIDE");
        command.ClassificationId.ShouldBe(dto.ClassificationId);
        command.Properties.ShouldBe(dto.Properties);
        command.Properties.ShouldNotBeSameAs(dto.Properties);
        command.Relation.ShouldNotBeNull();
        command.Relation.PredicateUri.ShouldBe("https://ibpdi.org/ontology/2.0/hasAddress");
        command.Relation.InstanceId.ShouldBe("other");
        command.Relation.Direction.ShouldBe(Direction.To);
    }

    [Fact]
    public void CreateInstance_WithoutRelationAndProperties_MapsToNoRelationAndEmptyProperties()
    {
        var dto = new Dto.Request.CreateInstance { Name = "n", Properties = null!, Relation = null };

        var command = dto.ToCommand();

        command.Relation.ShouldBeNull();
        command.Properties.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(Direction.From, "other", "created")]
    [InlineData(Direction.To, "created", "other")]
    public void InitialRelation_IsSeenFromTheCreatedInstance(Direction direction, string subjectId, string objectId)
    {
        var relation = new CreateInstanceCommand.CreateInstanceWithRelation
        {
            PredicateUri = "uri",
            InstanceId = "other",
            Direction = direction
        };

        var mapped = relation.ToRelation("created");

        mapped.SubjectId.ShouldBe(subjectId);
        mapped.ObjectId.ShouldBe(objectId);
        mapped.PredicateUri.ShouldBe("uri");
        mapped.Label.ShouldBeNull();
    }

    [Fact]
    public void CreateRelations_MapToModels_WithoutLabel()
    {
        var relations = new[]
        {
            new Dto.Request.CreateRelation { SubjectId = "s1", ObjectId = "o1", PredicateUri = "p1" },
            new Dto.Request.CreateRelation { SubjectId = "s2", ObjectId = "o2", PredicateUri = "p2" }
        };

        var models = relations.ToModels();

        models.Count.ShouldBe(2);
        models[0].SubjectId.ShouldBe("s1");
        models[0].ObjectId.ShouldBe("o1");
        models[0].PredicateUri.ShouldBe("p1");
        models[0].Label.ShouldBeNull();
        models[1].SubjectId.ShouldBe("s2");
    }

    [Fact]
    public void CreateRelations_Null_MapsToEmpty()
    {
        ((IEnumerable<Dto.Request.CreateRelation>?)null).ToModels().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Address has Building")]
    [InlineData(null)]
    public void Relation_MapsToReadModel_KeepingAMissingLabelNull(string? label)
    {
        var relation = new InstanceRelation { SubjectId = "s", ObjectId = "o", PredicateUri = "p", Label = label };

        var dto = relation.ToDto();

        dto.SubjectId.ShouldBe("s");
        dto.ObjectId.ShouldBe("o");
        dto.PredicateUri.ShouldBe("p");
        dto.Label.ShouldBe(label);
    }

    [Fact]
    public void InstanceMetadata_IsFlattened()
    {
        var properties = new[]
        {
            new Dto.MetadataProperty { Id = "p1", Name = "Name", Value = "RIVERSIDE", IsReadOnly = true, Min = "1" }
        };
        var response = new InstanceMetadataResult
        {
            Metadata = new InstanceMetaData { Id = "i1", Name = "RIVERSIDE", ClassificationId = "c1" },
            MetadataProperties = properties,
            ClassificationName = "Building"
        };

        var dto = response.ToDto();

        dto.Id.ShouldBe("i1");
        dto.Name.ShouldBe("RIVERSIDE");
        dto.ClassificationId.ShouldBe("c1");
        dto.ClassificationName.ShouldBe("Building");
        dto.Properties.ShouldHaveSingleItem().ShouldBeSameAs(properties[0]);
    }

    [Fact]
    public void InstanceMetadata_WithoutProperties_IsFlattened_AndNullPropertiesBecomeEmpty()
    {
        var data = new InstanceMetadataResult
        {
            Metadata = new InstanceMetaData { Id = "i2", Name = "Street 1", ClassificationId = "c2" },
            MetadataProperties = null!,
            ClassificationName = "Address"
        };

        var dto = data.ToDto();

        dto.Id.ShouldBe("i2");
        dto.Name.ShouldBe("Street 1");
        dto.ClassificationId.ShouldBe("c2");
        dto.ClassificationName.ShouldBe("Address");
        dto.Properties.ShouldBeEmpty();
    }
}
