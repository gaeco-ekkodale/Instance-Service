// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Api.Endpoints.Instances;
using FastEndpoints.Testing;
using Gaeco.Instance.Api.Tests.TestData;
using Gaeco.Instance.Api.Options;
using Gaeco.Instance.Api.Utilities.Provider;
using Gaeco.Instance.Domain.Repositories;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Graph;
using Gaeco.Instance.Domain.Models.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;
using Shouldly;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Gaeco.Instance.Api.Tests.Endpoints;

using Instance = Gaeco.Instance.Domain.Models.Instance;

/// <summary>
/// The HTTP contract the MVC controllers had, now served by FastEndpoints: routes, status codes,
/// error bodies, authentication and the JSON shape (camelCase, enums as strings, nulls kept).
/// </summary>
[Collection(nameof(EndpointTestCollection))]
public class EndpointTests(InstanceServiceApp app) : TestBase<InstanceServiceApp>
{
    private const string UseCaseId = "3fa85f64-5717-4562-b3fc-2c963f66afa6";
    private static readonly Guid UseCase = Guid.Parse(UseCaseId);
    private const string Building = "https://ibpdi.datacat.org/class/Building";
    private const string Address = "https://ibpdi.datacat.org/class/Address";
    private const string HasAddress = "https://ibpdi.org/ontology/2.0/hasAddress";
    private const string Unlabelled = "https://ibpdi.org/ontology/2.0/unlabelled";

    protected override ValueTask SetupAsync()
    {
        app.Reset();
        return ValueTask.CompletedTask;
    }

    [Theory]
    [InlineData("GET", $"/{UseCaseId}/Instances/graph")]
    [InlineData("GET", $"/{UseCaseId}/Instances/i1")]
    [InlineData("DELETE", $"/{UseCaseId}/Instances/i1/relation?objectId=o&predicateUri=p")]
    [InlineData("GET", $"/api/Classifications/usecase/{UseCaseId}")]
    [InlineData("GET", "/Ontology/abc")]
    [InlineData("GET", "/api/UseCases")]
    public async Task Endpoints_RequireAToken(string method, string url)
    {
        using var response = await app.Client.SendAsync(new HttpRequestMessage(new HttpMethod(method), url), Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.ToString().ShouldStartWith("Bearer");
    }

    [Fact]
    public async Task Graph_IsCamelCase_WithEnumsAsStrings_AndKeepsAMissingLabelNull()
    {
        var building = new Instance
        {
            Id = "b1",
            Name = "RIVERSIDE",
            ClassificationId = Building,
            Relations =
            [
                new InstanceRelation { SubjectId = "b1", ObjectId = "a1", PredicateUri = HasAddress },
                new InstanceRelation { SubjectId = "b1", ObjectId = "a1", PredicateUri = Unlabelled }
            ]
        };
        app.Instances.ReturnsGraph([building, new Instance { Id = "a1", Name = "Street 1", ClassificationId = Address }]);
        app.AccessRights.ReturnsRights(
        [
            new AccessRight { UseCaseId = UseCase, ClassificationIdentifier = Building, Right = PropertyRight.Read }
        ]);
        app.Ontology.GetRelationLabelsAsync(Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, string> { [HasAddress] = "has Address" });
        app.Reconstruction.GetClassificationNamesAsync(Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, string> { [Building] = "Building" });
        app.Reconstruction.GetClassificationSummariesAsync(Arg.Any<CancellationToken>())
            .Returns([new ClassificationSummary(Building, "Building", "IBPDI")]);

        using var response = await app.AuthenticatedClient.GetAsync($"/{UseCaseId}/Instances/graph", Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/json");
        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(Cancellation))!;

        var instance = json["instances"]!.AsArray().ShouldHaveSingleItem()!;
        instance.ToJsonString().ShouldBe(
            """{"id":"b1","name":"RIVERSIDE","classificationId":"https://ibpdi.datacat.org/class/Building","classificationName":"Building","guidelineName":"IBPDI","version":0,"status":"active","accessibility":"ReadOnly"}""");

        var relations = json["relations"]!.AsArray();
        relations.Count.ShouldBe(2);
        relations[0]!.ToJsonString().ShouldBe(
            """{"subjectId":"b1","objectId":"a1","predicateUri":"https://ibpdi.org/ontology/2.0/hasAddress","label":"has Address"}""");
        relations[1]!["label"].ShouldBeNull();
        relations[1]!.AsObject().ContainsKey("label").ShouldBeTrue();

        // The read stops with the request: the graph is read with the request's token.
        await app.Instances.Received(1).GetGraph(Arg.Any<Guid>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Is<CancellationToken>(ct => ct.CanBeCanceled));
    }

    [Fact]
    public async Task GraphPart_HasTheGivenInstancesWithEveryRelationTouchingThem_LeavingOutUnknownIdsAndClassificationsWithoutARight()
    {
        const string Secret = "https://example.org/class/Secret";
        app.AccessRights.ReturnsRights(
        [
            new AccessRight { UseCaseId = UseCase, ClassificationIdentifier = Building, Right = PropertyRight.Write },
            new AccessRight { UseCaseId = UseCase, ClassificationIdentifier = Address, Right = PropertyRight.Read },
        ]);
        app.Instances.ReturnsGraph(
        [
            new Instance { Id = "b1", Name = "RIVERSIDE", ClassificationId = Building, Relations = [new() { SubjectId = "b1", ObjectId = "a1", PredicateUri = HasAddress }] },
            new Instance { Id = "a1", Name = "Street 1", ClassificationId = Address },
            new Instance { Id = "s1", Name = "Vault", ClassificationId = Secret, Relations = [new() { SubjectId = "s1", ObjectId = "a1", PredicateUri = HasAddress }] },
            new Instance { Id = "b2", Name = "Other", ClassificationId = Building },
        ]);
        app.Ontology.GetRelationLabelsAsync(Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, string> { [HasAddress] = "has Address" });
        app.Reconstruction.GetClassificationNamesAsync(Arg.Any<CancellationToken>()).Returns(new Dictionary<string, string>());
        app.Reconstruction.GetClassificationSummariesAsync(Arg.Any<CancellationToken>()).Returns([]);

        using var response = await app.AuthenticatedClient.PostAsync(
            $"/{UseCaseId}/Instances/graph/part",
            new StringContent("""["b1","s1","unknown"]""", Encoding.UTF8, "application/json"),
            Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(Cancellation))!;
        json["instances"]!.AsArray().ShouldHaveSingleItem()!.ToJsonString().ShouldBe(
            """{"id":"b1","name":"RIVERSIDE","classificationId":"https://ibpdi.datacat.org/class/Building","classificationName":"https://ibpdi.datacat.org/class/Building","guidelineName":"","version":0,"status":"active","accessibility":"FullControl"}""");
        json["relations"]!.AsArray().ShouldHaveSingleItem()!.ToJsonString().ShouldBe(
            """{"subjectId":"b1","objectId":"a1","predicateUri":"https://ibpdi.org/ontology/2.0/hasAddress","label":"has Address"}""");
        // Read among the classifications with a right only, and stopped with the request.
        await app.Instances.Received(1).GetGraphPart(
            Arg.Any<Guid>(), Arg.Is<IReadOnlyCollection<string>>(ids => ids.SequenceEqual(new[] { "b1", "s1", "unknown" })),
            Arg.Is<IReadOnlyCollection<string>>(ids => ids.Order().SequenceEqual(new[] { Address, Building }.Order())),
            Arg.Is<CancellationToken>(ct => ct.CanBeCanceled));
    }

    [Fact]
    public async Task GraphOverview_IsCamelCase_WithTheTotals()
    {
        app.AccessRights.ReturnsRights(
        [
            new AccessRight { UseCaseId = UseCase, ClassificationIdentifier = Building, Right = PropertyRight.Write },
            new AccessRight { UseCaseId = UseCase, ClassificationIdentifier = Address, Right = PropertyRight.Read },
        ]);
        app.Instances.CountInstances(Arg.Any<Guid?>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, int> { [Building] = 3, [Address] = 2 });
        app.Instances.CountRelations(Arg.Any<Guid>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns([new ClassLink(Building, HasAddress, Address, 2)]);
        app.Ontology.GetRelationLabelsAsync(Arg.Any<CancellationToken>()).Returns(new Dictionary<string, string>());
        app.Reconstruction.GetClassificationNamesAsync(Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, string> { [Building] = "Building", [Address] = "Address" });
        app.Reconstruction.GetClassificationSummariesAsync(Arg.Any<CancellationToken>()).Returns([]);

        using var response = await app.AuthenticatedClient.GetAsync($"/{UseCaseId}/Instances/graph/overview", Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(Cancellation))!;
        json["instanceCount"]!.GetValue<int>().ShouldBe(5);
        json["relationCount"]!.GetValue<int>().ShouldBe(2);
        json["classes"]![0]!.ToJsonString().ShouldBe(
            """{"classificationId":"https://ibpdi.datacat.org/class/Building","classificationName":"Building","guidelineName":"","accessibility":"FullControl","instanceCount":3}""");
        json["links"]![0]!.ToJsonString().ShouldBe(
            """{"subjectClassificationId":"https://ibpdi.datacat.org/class/Building","predicateUri":"https://ibpdi.org/ontology/2.0/hasAddress","label":null,"objectClassificationId":"https://ibpdi.datacat.org/class/Address","count":2}""");
    }

    [Fact]
    public async Task ClassesGraph_TakesTheClassificationsAsRepeatedQueryParameters()
    {
        app.AccessRights.ReturnsRights(
        [
            new AccessRight { UseCaseId = UseCase, ClassificationIdentifier = Building, Right = PropertyRight.Read },
            new AccessRight { UseCaseId = UseCase, ClassificationIdentifier = Address, Right = PropertyRight.Read },
        ]);
        app.Instances.ReturnsGraph(
        [
            new Instance { Id = "b1", Name = "RIVERSIDE", ClassificationId = Building },
            new Instance { Id = "a1", Name = "Street 1", ClassificationId = Address },
        ]);
        app.Ontology.GetRelationLabelsAsync(Arg.Any<CancellationToken>()).Returns(new Dictionary<string, string>());
        app.Reconstruction.GetClassificationNamesAsync(Arg.Any<CancellationToken>()).Returns(new Dictionary<string, string>());
        app.Reconstruction.GetClassificationSummariesAsync(Arg.Any<CancellationToken>()).Returns([]);

        using var response = await app.AuthenticatedClient.GetAsync(
            $"/{UseCaseId}/Instances/graph/classes?classificationIds={Uri.EscapeDataString(Building)}&classificationIds={Uri.EscapeDataString(Address)}",
            Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(Cancellation))!;
        json["instances"]!.AsArray().Select(i => i!["id"]!.GetValue<string>()).ShouldBe(["b1", "a1"], ignoreOrder: true);
    }

    [Fact]
    public async Task Neighbourhood_OfAnInstanceOutsideTheUseCase_Is404()
    {
        app.Instances.GetNeighbourhood(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns((Neighbourhood?)null);

        using var response = await app.AuthenticatedClient.GetAsync($"/{UseCaseId}/Instances/missing/neighbourhood", Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task UnknownInstance_Is404_WithThePlainTextMessage()
    {
        using var response = await app.AuthenticatedClient.GetAsync($"/{UseCaseId}/Instances/missing", Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("text/plain");
        (await response.Content.ReadAsStringAsync(Cancellation)).ShouldBe("Entity of type InstanceMetaData with id missing not found");
    }

    [Fact]
    public async Task Update_OfAnUnknownInstance_Is404()
    {
        using var response = await app.AuthenticatedClient.PutAsync($"/{UseCaseId}/Instances/missing",
            Json(new { name = "x", properties = new Dictionary<string, string>() }), Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("PUT", $"/{UseCaseId}/Instances/i1")]
    [InlineData("POST", $"/{UseCaseId}/Instances")]
    [InlineData("POST", $"/{UseCaseId}/Instances/metadata")]
    [InlineData("POST", $"/{UseCaseId}/Instances/cards")]
    [InlineData("POST", $"/{UseCaseId}/Instances/relation")]
    [InlineData("POST", $"/{UseCaseId}/Instances/relations")]
    public async Task AMissingBody_Is400(string method, string url)
    {
        using var response = await app.AuthenticatedClient.SendAsync(
            new HttpRequestMessage(new HttpMethod(method), url) { Content = new StringContent("null", Encoding.UTF8, "application/json") },
            Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task InstanceCards_OfNoIds_IsAnEmptyArray()
    {
        using var response = await app.AuthenticatedClient.PostAsync($"/{UseCaseId}/Instances/cards", Json(Array.Empty<string>()), Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(Cancellation)).ShouldBe("[]");
    }

    [Fact]
    public async Task InstanceCards_OfTooManyIds_Is400()
    {
        var ids = Enumerable.Range(0, GetInstanceCardsEndpoint.MaxInstanceIds + 1).Select(i => $"i{i}").ToArray();
        using var response = await app.AuthenticatedClient.PostAsync($"/{UseCaseId}/Instances/cards", Json(ids), Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task InstancesMetadata_OfNoIds_IsAnEmptyArray()
    {
        using var response = await app.AuthenticatedClient.PostAsync($"/{UseCaseId}/Instances/metadata", Json(Array.Empty<string>()), Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(Cancellation)).ShouldBe("[]");
    }

    [Fact]
    public async Task OntologyRelations_DecodeTheUriFromTheRoute()
    {
        app.Ontology.GetRelationsForClassAsync(Building, Arg.Any<CancellationToken>()).Returns(
        [
            new OntologyTriple(Building, HasAddress, Address, "has Address")
        ]);

        using var response = await app.AuthenticatedClient.GetAsync($"/Ontology/{Uri.EscapeDataString(Building)}", Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(Cancellation)).ShouldBe(
            """[{"subjectId":"https://ibpdi.datacat.org/class/Building","predicateId":"https://ibpdi.org/ontology/2.0/hasAddress","label":"has Address","objectId":"https://ibpdi.datacat.org/class/Address"}]""");
    }

    [Fact]
    public async Task OpenApiDocument_IsServedAtTheOldPath_WithTheOldOperationIds()
    {
        using var response = await app.Client.GetAsync("/swagger/v1/swagger.json", Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var document = JsonNode.Parse(await response.Content.ReadAsStringAsync(Cancellation))!;
        var operationIds = document["paths"]!.AsObject()
            .SelectMany(path => path.Value!.AsObject().Select(operation => (string)operation.Value!["operationId"]!))
            .ToList();
        operationIds.ShouldBe(
        [
            "GetClassificationsByUseCaseUserGroup", "GetClassificationByUseCaseUserGroup", "GetGraph", "GetFilteredGraph",
            "UpdateInstance", "GetInstance", "DeleteInstance", "CreateInstance", "GetInstancesMetadata", "CreateRelation",
            "CreateRelations", "DeleteRelations", "DeleteRelation", "GetRelations", "GetUseCases",
            "GetGraphOverview", "GetClassesGraph", "GetNeighbourhood", "SearchInstances",
            "GetDeactivatedClassifications", "PurgeDeactivatedInstances", "PurgeAllDeactivatedInstances",
            "GetInstanceCards", "GetGraphPart", "GetPositions", "SavePositions",
            "RestoreInstance", "GetArchivedInstances", "UpdateInstances", "DeleteInstances",
            "Browse", "GetClassificationCounts", "GetRelationCounts", "GetSchemas",
            "ApplyRelationChanges", "AcquireLocks", "GetLocks", "ReleaseLocks"
        ], ignoreOrder: true);
        document["components"]!["schemas"]!.AsObject().ContainsKey("InstanceService.Api.Dto.Graph").ShouldBeTrue();
    }

    [Fact]
    public async Task OpenApiDocument_KeepsTheSchemaNameAndValuesOfTheStorageType()
    {
        // Generated clients import the storage type under this schema name.
        using var response = await app.Client.GetAsync("/swagger/v1/swagger.json", Cancellation);

        var schemas = JsonNode.Parse(await response.Content.ReadAsStringAsync(Cancellation))!["components"]!["schemas"]!.AsObject();
        var storageType = schemas["Guideline.Model.Enums.StorageType"].ShouldNotBeNull();
        storageType["enum"]!.AsArray().Select(value => (string)value!)
            .ShouldBe(["Boolean", "Character", "Integer", "Real", "String", "Time", "Date"]);
        schemas.ContainsKey("InstanceService.Domain.Models.Enums.StorageType").ShouldBeFalse();
    }

    [Fact]
    public async Task OpenApiDocument_DescribesTheParametersOfEveryOperation()
    {
        // FastEndpoints takes the descriptions from the request DTO's schema and strips it, so a DTO
        // shared by several endpoints only described the parameters of the first one it processed.
        using var response = await app.Client.GetAsync("/swagger/v1/swagger.json", Cancellation);

        var document = JsonNode.Parse(await response.Content.ReadAsStringAsync(Cancellation))!;
        var undescribed = document["paths"]!.AsObject()
            .SelectMany(path => path.Value!.AsObject().SelectMany(operation =>
                (operation.Value!["parameters"]?.AsArray() ?? [])
                    .Where(parameter => string.IsNullOrEmpty((string?)parameter!["description"]))
                    .Select(parameter => $"{operation.Value!["operationId"]}.{parameter!["name"]}")))
            .ToList();
        undescribed.ShouldBeEmpty();
    }

    [Fact]
    public async Task UseCases_AreTheUseCasesOfTheCallersGroups_WithNameAndDescription()
    {
        var fireProtection = "6f1c0000-0000-0000-0000-000000000001";
        var acoustics = "6f1c0000-0000-0000-0000-000000000002";
        app.UserGroups.GetUserGroupIdsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(["group-1"]);
        app.UseCases.GetUseCasesAsync(Arg.Is<IEnumerable<string>>(g => g.SequenceEqual(new[] { "group-1" })), Arg.Any<CancellationToken>())
            .Returns(
            [
                new Gaeco.UseCase.Projection.UseCaseInfo(Guid.Parse(acoustics), "Acoustics", null),
                new Gaeco.UseCase.Projection.UseCaseInfo(Guid.Parse(fireProtection), "Fire protection", "Fire ratings")
            ]);

        using var response = await app.AuthenticatedClient.GetAsync("/api/UseCases", Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(Cancellation)).ShouldBe(
            """[{"id":"6f1c0000-0000-0000-0000-000000000002","name":"Acoustics","description":null},{"id":"6f1c0000-0000-0000-0000-000000000001","name":"Fire protection","description":"Fire ratings"}]""");
        // The groups are read from the bearer token, passed without its scheme.
        await app.UserGroups.Received(1).GetUserGroupIdsAsync(Arg.Is<string>(t => t.Length > 0 && !t.StartsWith("Bearer")), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UseCases_AreOnlyThoseAssignedToTheApp()
    {
        var fireProtection = "6f1c0000-0000-0000-0000-000000000001";
        var acoustics = "6f1c0000-0000-0000-0000-000000000002";
        app.UserGroups.GetUserGroupIdsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(["group-1"]);
        app.UseCases.GetUseCasesAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns(
            [
                new Gaeco.UseCase.Projection.UseCaseInfo(Guid.Parse(acoustics), "Acoustics", null),
                new Gaeco.UseCase.Projection.UseCaseInfo(Guid.Parse(fireProtection), "Fire protection", "Fire ratings")
            ]);
        app.AssignedUseCases.GetAsync(Arg.Any<CancellationToken>()).Returns(new HashSet<Guid> { Guid.Parse(fireProtection) });

        using var response = await app.AuthenticatedClient.GetAsync("/api/UseCases", Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(Cancellation)).ShouldBe(
            """[{"id":"6f1c0000-0000-0000-0000-000000000001","name":"Fire protection","description":"Fire ratings"}]""");
    }

    [Fact]
    public async Task UseCases_ReadTheToken_WhateverTheCaseOfItsScheme()
    {
        app.UserGroups.GetUserGroupIdsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(["group-1"]);
        app.UseCases.GetUseCasesAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>()).Returns([]);
        var token = InstanceServiceApp.Token();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/UseCases");
        request.Headers.TryAddWithoutValidation("Authorization", $"bearer {token}");

        using var response = await app.Client.SendAsync(request, Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        await app.UserGroups.Received(1).GetUserGroupIdsAsync(token, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UseCases_AreEmpty_WhenTheCallersGroupsHaveNoRight()
    {
        app.UserGroups.GetUserGroupIdsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns([]);
        app.UseCases.GetUseCasesAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>()).Returns([]);

        using var response = await app.AuthenticatedClient.GetAsync("/api/UseCases", Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(Cancellation)).ShouldBe("[]");
    }

    /// <summary>
    /// The use case projection reads no configuration either; it gets the same broker address, a
    /// consumer group of the service's client and its login.
    /// </summary>
    [Fact]
    public void UseCaseProjection_GetsTheAddressOfTheServiceKafkaOptions()
    {
        var projection = app.Services.GetRequiredService<IOptions<Gaeco.UseCase.Projection.UseCaseProjectionOptions>>().Value;

        projection.BootstrapServers.ShouldBe("localhost:9092");
        projection.ConsumerGroup.ShouldBe("core-instance.usecase");
        projection.ConfigureKafka.ShouldNotBeNull();
    }

    /// <summary>
    /// The guideline projection reads no configuration; it gets the broker address and the login of
    /// <see cref="KafkaOptions"/>.
    /// </summary>
    [Fact]
    public void GuidelineProjection_GetsTheAddressOfTheServiceKafkaOptions()
    {
        var kafka = app.Services.GetRequiredService<IOptions<KafkaOptions>>().Value;
        var projection = app.Services.GetRequiredService<IOptions<Gaeco.Guideline.Projection.GuidelineProjectionOptions>>().Value;

        projection.BootstrapServers.ShouldBe("localhost:9092");
        projection.BootstrapServers.ShouldBe(kafka.Address);
        projection.ConsumerGroup.ShouldBe("core-instance.guideline");

        var config = new Confluent.Kafka.ConsumerConfig();
        projection.ConfigureKafka!(config);
        config.SaslOauthbearerClientId.ShouldBe(kafka.ClientId);
    }

    private static StringContent Json(object value) =>
        new(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json");
}

/// <summary>The endpoint tests share one app and its substitutes, so they run one after another.</summary>
[CollectionDefinition(nameof(EndpointTestCollection), DisableParallelization = true)]
public class EndpointTestCollection;
