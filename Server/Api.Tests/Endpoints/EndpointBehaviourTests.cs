// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using FastEndpoints.Testing;
using Gaeco.Graph.Contracts;
using Gaeco.Guideline.Contracts;
using Gaeco.Instance.Api.Tests.TestData;
using Gaeco.Instance.Infrastructure;
using Gaeco.Instance.Domain.Repositories;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Enums;
using Gaeco.Instance.Domain.Models.Graph;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Shouldly;
using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Gaeco.Instance.Api.Tests.Endpoints;

using Instance = Gaeco.Instance.Domain.Models.Instance;

/// <summary>
/// What the endpoints answer on their write paths and when something is missing or not allowed:
/// status code, content type and body. Which 404 is plain text and which one is a problem
/// document is what clients see today, so it is pinned here. A refused access is a 403.
/// </summary>
[Collection(nameof(EndpointTestCollection))]
public class EndpointBehaviourTests(InstanceServiceApp app) : TestBase<InstanceServiceApp>
{
    private const string UseCaseId = "3fa85f64-5717-4562-b3fc-2c963f66afa6";
    private static readonly Guid UseCase = Guid.Parse(UseCaseId);
    private const string UserGroupId = "11111111-1111-1111-1111-111111111111";
    private const string Building = "https://ibpdi.datacat.org/class/Building";
    private const string PlainText = "text/plain";
    // The middleware asks for application/problem+json, WriteAsJsonAsync answers with application/json.
    private const string ProblemJson = "application/json";
    // FastEndpoints answers a failed validation itself.
    private const string ValidationProblemJson = "application/problem+json";
    private const string ServerError = """{"title":"An unexpected error occurred.","status":500}""";

    private static string Forbidden(string message) => $$"""{"title":"Forbidden","status":403,"detail":"{{message}}"}""";

    protected override ValueTask SetupAsync()
    {
        app.Reset();
        return ValueTask.CompletedTask;
    }

    // ── 404 ──────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("PUT", $"/{UseCaseId}/Instances/missing", """{"name":"x","properties":{}}""")]
    [InlineData("DELETE", $"/{UseCaseId}/Instances/missing", null)]
    [InlineData("POST", $"/{UseCaseId}/Instances/relation", """{"subjectId":"missing","objectId":"o","predicateUri":"p"}""")]
    [InlineData("POST", $"/{UseCaseId}/Instances/relations", """[{"subjectId":"missing","objectId":"o","predicateUri":"p"}]""")]
    public async Task AnInstanceWithoutMetadata_Is404_WithThePlainTextMessage(string method, string url, string? body)
    {
        using var response = await SendAsync(method, url, body);

        await ShouldBe(response, HttpStatusCode.NotFound, PlainText, "Entity of type InstanceMetaData with id missing not found");
    }

    [Theory]
    [InlineData($"/{UseCaseId}/Instances/missing/relations")]
    [InlineData($"/{UseCaseId}/Instances/missing/relation?objectId=o&predicateUri=p")]
    public async Task DeletingRelationsOfAnUnknownInstance_Is404_AsProblemDocument(string url)
    {
        using var response = await SendAsync("DELETE", url);

        await ShouldBe(response, HttpStatusCode.NotFound, ProblemJson,
            """{"title":"Not Found","status":404,"detail":"Entity of type Instance with id missing not found"}""");
    }

    // ── 400 ──────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData($"/{UseCaseId}/Instances/relation", """{"subjectId":"same","objectId":"same","predicateUri":"p"}""", "body")]
    [InlineData($"/{UseCaseId}/Instances/relations", """[{"subjectId":"other","objectId":"same","predicateUri":"p"},{"subjectId":"same","objectId":"same","predicateUri":"p"}]""", "relations[1]")]
    public async Task ARelationFromAnInstanceToItself_Is400_AndCreatesNothing(string url, string body, string field)
    {
        Seed("same");
        Seed("other");
        GrantWrite();

        using var response = await SendAsync("POST", url, body);

        await ShouldBe(response, HttpStatusCode.BadRequest, ValidationProblemJson,
            $$$"""{"statusCode":400,"message":"One or more errors occurred!","errors":{"{{{field}}}":["Instance same cannot be related to itself."]}}""");
        await app.Instances.DidNotReceiveWithAnyArgs().CreateRelations(default(IEnumerable<InstanceRelation>)!);
    }

    // ── Refused or failed requests ───────────────────────────────────────────

    [Fact]
    public async Task ReadingTheMetadataWithoutTheRight_Is403()
    {
        Seed("no-read-right");
        GrantNothing();

        using var response = await SendAsync("GET", $"/{UseCaseId}/Instances/no-read-right");

        await ShouldBe(response, HttpStatusCode.Forbidden, ProblemJson,
            Forbidden("You do not have permission to receive the metadata of this instance."));
    }

    [Fact]
    public async Task CreatingAnInstanceWithoutTheRight_Is403_AndCreatesNothing()
    {
        GrantNothing();

        using var response = await SendAsync("POST", $"/{UseCaseId}/Instances", $$"""{"name":"x","classificationId":"{{Building}}"}""");

        await ShouldBe(response, HttpStatusCode.Forbidden, ProblemJson,
            Forbidden("You do not have permission to create instances of this type."));
        app.Outbox.Saved.ShouldBeEmpty();
    }

    [Fact]
    public async Task CreatingAnInstanceRelatedToAnInstanceWithoutARight_Is403_AndCreatesNothing()
    {
        GrantWrite();
        Seed("hidden");
        app.Instances.GetMetadata("hidden", Arg.Any<CancellationToken>())
            .Returns(new InstanceMetaData { Id = "hidden", Name = "hidden", ClassificationId = "https://example.org/class/Secret" });

        using var response = await SendAsync("POST", $"/{UseCaseId}/Instances",
            $$$"""{"name":"x","classificationId":"{{{Building}}}","relation":{"predicateUri":"p","instanceId":"hidden","direction":"From"}}""");

        await ShouldBe(response, HttpStatusCode.Forbidden, ProblemJson,
            Forbidden("You do not have permission to relate an instance of this type to the given instance."));
        app.Outbox.Saved.ShouldBeEmpty();
    }

    [Fact]
    public async Task DeletingAnInstanceWithoutTheRight_Is403_AndDeletesNothing()
    {
        Seed("no-delete-right");
        GrantNothing();

        using var response = await SendAsync("DELETE", $"/{UseCaseId}/Instances/no-delete-right");

        await ShouldBe(response, HttpStatusCode.Forbidden, ProblemJson,
            Forbidden("You do not have permission to receive the metadata of this instance."));
        app.Outbox.Saved.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("PUT", $"/{UseCaseId}/Instances/i1", """{"name":"renamed","properties":{}}""")]
    [InlineData("POST", $"/{UseCaseId}/Instances", $$"""{"name":"x","classificationId":"{{Building}}"}""")]
    [InlineData("GET", $"/{UseCaseId}/Instances/i1", null)]
    [InlineData("GET", $"/api/Classifications/usecase/{UseCaseId}", null)]
    public async Task AUseCaseNotAssignedToTheApp_Is403_BeforeAnythingIsReadOrWritten(string method, string url, string? body)
    {
        Seed("i1");
        GrantWrite();
        app.AssignedUseCases.GetAsync(Arg.Any<CancellationToken>()).Returns(new HashSet<Guid>());

        using var response = await SendAsync(method, url, body);

        await ShouldBe(response, HttpStatusCode.Forbidden, ProblemJson, Forbidden(
            $"App core-instance is not assigned to use case {UseCaseId}. An admin assigns use cases to the app in PlatformConfig."));
        app.Outbox.Saved.ShouldBeEmpty();
        // Every endpoint of a use case reads the caller's groups first.
        await app.UserGroups.DidNotReceiveWithAnyArgs().GetUserGroupIdsAsync(default!, default);
    }

    [Fact]
    public async Task ChangingAnInstanceAnotherUserIsEditing_Is409_NamesTheEditor_AndUpdatesNothing()
    {
        Seed("locked");
        GrantWrite();
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<InstanceServiceDbContext>();
            db.InstanceLocks.Add(new Gaeco.Instance.Domain.Models.Navigation.InstanceLock
            {
                InstanceId = "locked", UseCaseId = UseCase, UserId = "someone-else", UserName = "Anna",
                LockedAt = DateTimeOffset.UtcNow, ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
            });
            db.SaveChanges();
        }

        using var response = await SendAsync("PUT", $"/{UseCaseId}/Instances/locked", """{"name":"renamed","properties":{}}""");

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("\"userName\":\"Anna\"");
        app.Outbox.Saved.ShouldBeEmpty();
    }

    [Fact]
    public async Task RenamingAnInstanceWithoutAWriteRight_Is403_AndUpdatesNothing()
    {
        Seed("read-only");
        GrantRead();

        using var response = await SendAsync("PUT", $"/{UseCaseId}/Instances/read-only", """{"name":"renamed","properties":{}}""");

        await ShouldBe(response, HttpStatusCode.Forbidden, ProblemJson,
            Forbidden("You do not have permission to update instances of this type."));
        app.Outbox.Saved.ShouldBeEmpty();
    }

    [Fact]
    public async Task CreatingANullRelation_Is400()
    {
        using var response = await SendAsync("POST", $"/{UseCaseId}/Instances/relations", "[null]");

        await ShouldBe(response, HttpStatusCode.BadRequest, ValidationProblemJson,
            """{"statusCode":400,"message":"One or more errors occurred!","errors":{"relations[0]":["A relation is required."]}}""");
        app.Outbox.Saved.ShouldBeEmpty();
    }

    [Fact]
    public async Task CreatingNoRelation_Is400()
    {
        GrantNothing();

        using var response = await SendAsync("POST", $"/{UseCaseId}/Instances/relations", "[]");

        await ShouldBe(response, HttpStatusCode.BadRequest, ValidationProblemJson,
            """{"statusCode":400,"message":"One or more errors occurred!","errors":{"relations":["At least one relation is required."]}}""");
    }

    [Theory]
    [InlineData("objectId=o", "predicateUri", "The predicate URI is required.")]
    [InlineData("predicateUri=p", "objectId", "The ID of the object is required.")]
    public async Task DeletingARelationWithoutObjectOrPredicate_Is400(string query, string field, string message)
    {
        using var response = await SendAsync("DELETE", $"/{UseCaseId}/Instances/lonely/relation?{query}");

        await ShouldBe(response, HttpStatusCode.BadRequest, ValidationProblemJson,
            $$$"""{"statusCode":400,"message":"One or more errors occurred!","errors":{"{{{field}}}":["{{{message}}}"]}}""");
        app.Outbox.Saved.ShouldBeEmpty();
    }

    [Fact]
    public async Task DeletingARelationThatDoesNotExist_Is404_AsProblemDocument()
    {
        GrantNothing();
        Seed("lonely");
        app.Instances.GetInstance("lonely", Arg.Any<CancellationToken>()).Returns(new Instance { Id = "lonely", ClassificationId = Building });

        using var response = await SendAsync("DELETE", $"/{UseCaseId}/Instances/lonely/relation?objectId=o&predicateUri=p");

        await ShouldBe(response, HttpStatusCode.NotFound, ProblemJson,
            """{"title":"Not Found","status":404,"detail":"A relation with the given parameters doesn't exist."}""");
    }

    [Fact]
    public async Task DeletingARelationWithoutTheRight_Is403_AndDeletesNothing()
    {
        GrantRead();
        app.Instances.GetInstance("subject", Arg.Any<CancellationToken>()).Returns(new Instance
        {
            Id = "subject",
            ClassificationId = Building,
            Relations = [new InstanceRelation { SubjectId = "subject", PredicateUri = "p", ObjectId = "object" }]
        });
        app.Instances.GetMetadata("object", Arg.Any<CancellationToken>())
            .Returns(new InstanceMetaData { Id = "object", Name = "object", ClassificationId = Building });

        using var response = await SendAsync("DELETE", $"/{UseCaseId}/Instances/subject/relation?objectId=object&predicateUri=p");

        await ShouldBe(response, HttpStatusCode.Forbidden, ProblemJson,
            Forbidden("The user is not allowed to delete the requested relation."));
        app.Outbox.Saved.ShouldBeEmpty();
    }

    [Fact]
    public async Task AClassificationThatIsNotAvailable_IsAServerError()
    {
        GrantWrite();

        using var response = await SendAsync("GET", $"/api/Classifications/usecase/{UseCaseId}/classification/{Uri.EscapeDataString(Building)}");

        await ShouldBe(response, HttpStatusCode.InternalServerError, ProblemJson, ServerError);
    }

    [Fact]
    public async Task UpdatingAnInstanceWhoseClassificationIsNotAvailable_IsAServerError_AndUpdatesNothing()
    {
        Seed("no-classification");
        GrantWrite();

        using var response = await SendAsync("PUT", $"/{UseCaseId}/Instances/no-classification", """{"name":"x","properties":{}}""");

        await ShouldBe(response, HttpStatusCode.InternalServerError, ProblemJson, ServerError);
        await app.Instances.DidNotReceiveWithAnyArgs().UpdateInstance(default!, default!, default!);
    }

    [Theory]
    [InlineData("garbage", "The query could not be interpreted.")]
    [InlineData(null, "A query is required.")]
    public async Task AFilteredGraphWithAnInvalidQuery_Is400_AndReadsNoGraph(string? query, string message)
    {
        GrantWrite();
        var url = $"/{UseCaseId}/Instances/filteredGraph" + (query is null ? string.Empty : $"?query={query}");

        using var response = await SendAsync("GET", url);

        await ShouldBe(response, HttpStatusCode.BadRequest, ValidationProblemJson,
            $$$"""{"statusCode":400,"message":"One or more errors occurred!","errors":{"query":["{{{message}}}"]}}""");
        await app.Instances.DidNotReceiveWithAnyArgs().GetInstances(default(Guid), default(IReadOnlyCollection<string>)!, default, default);
    }

    [Theory]
    [InlineData(null, "A non-empty request body is required.")]
    [InlineData("TooMany", "At most 1000 instance IDs are read at once.")]
    public async Task AGraphPartWithoutIdsOrWithTooMany_Is400_AndReadsNoGraph(string? body, string message)
    {
        GrantWrite();
        var json = body is null ? "null" : JsonSerializer.Serialize(Enumerable.Range(0, 1001).Select(i => $"id-{i}"));

        using var response = await SendAsync("POST", $"/{UseCaseId}/Instances/graph/part", json);

        await ShouldBe(response, HttpStatusCode.BadRequest, ValidationProblemJson,
            $$$"""{"statusCode":400,"message":"One or more errors occurred!","errors":{"instanceIds":["{{{message}}}"]}}""");
        await app.Instances.DidNotReceiveWithAnyArgs().GetGraphPart(default!, default!, default);
    }

    [Fact]
    public async Task AGraphPartOfAsManyIdsAsAllowed_IsRead()
    {
        GrantWrite();
        app.Instances.GetGraphPart(Arg.Any<Guid>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(GraphPart.Empty);

        using var response = await SendAsync("POST", $"/{UseCaseId}/Instances/graph/part",
            JsonSerializer.Serialize(Enumerable.Range(0, 1000).Select(i => $"id-{i}")));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        await app.Instances.Received(1).GetGraphPart(
            Arg.Any<Guid>(), Arg.Is<IReadOnlyCollection<string>>(ids => ids.Count == 1000), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OntologyRelationsOfABlankUri_Are400_WithThePlainTextMessage()
    {
        using var response = await SendAsync("GET", "/Ontology/%20");

        await ShouldBe(response, HttpStatusCode.BadRequest, PlainText, "Object URI cannot be null or empty.");
    }

    [Fact]
    public async Task OntologyRelationsOfAnUriThatDecodesToBlank_AreAServerError()
    {
        using var response = await SendAsync("GET", "/Ontology/%2520");

        await ShouldBe(response, HttpStatusCode.InternalServerError, ProblemJson, ServerError);
    }

    // ── Successful writes ────────────────────────────────────────────────────

    [Fact]
    public async Task CreatingAnInstance_Is202_WithItsIdAndEventId_AndUpsertsTheNode_AsASource()
    {
        GrantWrite();
        app.Reconstruction.GetClassificationAsync(Building, Arg.Any<CancellationToken>())
            .Returns(new ClassificationContent { Identifier = Building, Name = "Building", Properties = [] });

        using var response = await SendAsync("POST", $"/{UseCaseId}/Instances", $$"""{"name":"x","classificationId":"{{Building}}"}""");

        var node = app.Outbox.Saved.ShouldHaveSingleItem();
        node.Type.ShouldBe(GraphEventTypes.NodeUpserted);
        RecordingOutbox.BasedOn(node).ShouldBeNull();
        var id = RecordingOutbox.Body<NodeUpserted>(node).NodeId;
        await ShouldBe(response, HttpStatusCode.Accepted, "application/json",
            $$"""{"id":"{{id}}","eventId":"{{node.Id}}","eventIds":["{{node.Id}}"]}""");
        await app.Instances.DidNotReceiveWithAnyArgs().CreateInstance(default!, default!, default(Dictionary<string, string>)!);
    }

    [Fact]
    public async Task UpdatingAnInstance_Is202_AndSendsTheChangedValues_BasedOnTheGivenVersion()
    {
        Seed("to-update");
        GrantPerProperty();
        app.Reconstruction.GetClassificationAsync(Building, Arg.Any<CancellationToken>()).Returns(GuidelineContents.EveryKind(Building));

        using var response = await SendAsync("PUT", $"/{UseCaseId}/Instances/to-update", """{"properties":{"Status":"Neu"},"version":3}""");

        var change = app.Outbox.Saved.ShouldHaveSingleItem();
        await ShouldBe(response, HttpStatusCode.Accepted, "application/json",
            $$"""{"id":null,"eventId":"{{change.Id}}","eventIds":["{{change.Id}}"]}""");
        change.Type.ShouldBe(GraphEventTypes.NodeUpserted);
        RecordingOutbox.BasedOn(change).ShouldBe(3);
        await app.Instances.DidNotReceiveWithAnyArgs().UpdateInstance(default!, default!, default!);
    }

    [Fact]
    public async Task AnUpdateThatChangesNothing_Is200_WithoutAnEventId()
    {
        Seed("unchanged");
        GrantPerProperty();
        app.Reconstruction.GetClassificationAsync(Building, Arg.Any<CancellationToken>()).Returns(GuidelineContents.EveryKind(Building));

        using var response = await SendAsync("PUT", $"/{UseCaseId}/Instances/unchanged", """{"name":"unchanged","properties":{},"version":3}""");

        await ShouldBe(response, HttpStatusCode.OK, "application/json", """{"id":null,"eventId":null,"eventIds":[]}""");
        app.Outbox.Saved.ShouldBeEmpty();
    }

    [Fact]
    public async Task DeletingAnInstance_Is202_AndSendsNodeDeleted_AndNoArchive()
    {
        Seed("to-delete");
        GrantWrite();

        using var response = await SendAsync("DELETE", $"/{UseCaseId}/Instances/to-delete");

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var change = app.Outbox.Saved.ShouldHaveSingleItem();
        RecordingOutbox.EventType(change).ShouldBe(GraphEventTypes.NodeDeleted);
        RecordingOutbox.Body<NodeDeleted>(change).NodeId.ShouldBe("to-delete");
        await app.Instances.DidNotReceiveWithAnyArgs().DeleteInstance(default!);
    }

    [Fact]
    public async Task DeletingSeveralInstances_Is202_WithTheBatchId_AndSendsOneChangeBatch()
    {
        Seed("bulk-delete-1");
        Seed("bulk-delete-2");
        GrantWrite();

        using var response = await SendAsync("POST", $"/{UseCaseId}/Instances/delete",
            """[{"id":"bulk-delete-1"},{"id":"bulk-delete-2"}]""");

        var batch = app.Outbox.Messages.ShouldHaveSingleItem();
        await ShouldBe(response, HttpStatusCode.Accepted, "application/json",
            $$"""{"id":null,"eventId":"{{batch.BatchId}}","eventIds":["{{batch.BatchId}}"]}""");
        batch.Events.Select(e => (RecordingOutbox.EventType(e), RecordingOutbox.Body<NodeDeleted>(e).NodeId))
            .ShouldBe([(GraphEventTypes.NodeDeleted, "bulk-delete-1"), (GraphEventTypes.NodeDeleted, "bulk-delete-2")]);
    }

    [Fact]
    public async Task DeletingSeveralInstances_OneOfThemUnknown_Is404_AndRecordsNothing()
    {
        Seed("bulk-known");
        GrantWrite();

        using var response = await SendAsync("POST", $"/{UseCaseId}/Instances/delete", """[{"id":"bulk-known"},{"id":"bulk-unknown"}]""");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        app.Outbox.Saved.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("[]", "Between 1 and 500 instances are required.")]
    [InlineData("""[{"id":"a"},{"id":"a"}]""", "An instance is listed twice.")]
    [InlineData("""[{"id":""}]""", "Every instance needs an id.")]
    public async Task WritingSeveralInstances_WithoutInstancesOrWithAnIdTwiceOrMissing_Is400(string body, string message)
    {
        using var delete = await SendAsync("POST", $"/{UseCaseId}/Instances/delete", body);
        using var update = await SendAsync("PUT", $"/{UseCaseId}/Instances", body);

        var expected = $$$"""{"statusCode":400,"message":"One or more errors occurred!","errors":{"instances":["{{{message}}}"]}}""";
        await ShouldBe(delete, HttpStatusCode.BadRequest, ValidationProblemJson, expected);
        await ShouldBe(update, HttpStatusCode.BadRequest, ValidationProblemJson, expected);
        app.Outbox.Saved.ShouldBeEmpty();
    }

    [Fact]
    public async Task UpdatingSeveralInstances_Is202_AndSendsOneChangeBatch_BasedOnTheGivenVersions()
    {
        Seed("bulk-update-1");
        Seed("bulk-update-2");
        GrantPerProperty();
        app.Reconstruction.GetClassificationAsync(Building, Arg.Any<CancellationToken>()).Returns(GuidelineContents.EveryKind(Building));

        using var response = await SendAsync("PUT", $"/{UseCaseId}/Instances",
            """[{"id":"bulk-update-1","properties":{"Status":"Neu"},"version":3},{"id":"bulk-update-2","properties":{"Status":"Alt"},"version":5}]""");

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var batch = app.Outbox.Messages.ShouldHaveSingleItem();
        batch.BatchId.ShouldNotBeNull();
        batch.Events.Select(e => (RecordingOutbox.Body<NodeUpserted>(e).NodeId, RecordingOutbox.BasedOn(e)))
            .ShouldBe([("bulk-update-1", (long?)3), ("bulk-update-2", (long?)5)]);
    }

    [Fact]
    public async Task RestoringAnInstance_Is202_AndSendsStatusActive_BasedOnItsVersion()
    {
        Seed("to-restore");
        GrantWrite();

        using var response = await SendAsync("POST", $"/{UseCaseId}/Instances/to-restore/restore");

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var change = app.Outbox.Saved.ShouldHaveSingleItem();
        RecordingOutbox.Body<NodeUpserted>(change).Status.ShouldBe(NodeStatus.Active);
        RecordingOutbox.BasedOn(change).ShouldNotBeNull();
    }

    [Fact]
    public async Task CreatingARelation_Is202_AndAssertsIt()
    {
        Seed("subject");
        Seed("object");
        GrantWrite();

        using var response = await SendAsync("POST", $"/{UseCaseId}/Instances/relation", """{"subjectId":"subject","objectId":"object","predicateUri":"p","subjectVersion":7}""");

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var change = app.Outbox.Saved.ShouldHaveSingleItem();
        change.Type.ShouldBe(GraphEventTypes.RelationUpserted);
        RecordingOutbox.BasedOn(change).ShouldBe(7);
        RecordingOutbox.Body<RelationUpserted>(change).Subject.ShouldBe("subject");
        await app.Instances.DidNotReceiveWithAnyArgs().CreateRelations(default(IEnumerable<InstanceRelation>)!);
    }

    [Fact]
    public async Task InstancesMetadata_LeavesOutTheUnknownOnes()
    {
        Seed("known");
        GrantWrite();

        using var response = await SendAsync("POST", $"/{UseCaseId}/Instances/metadata", """["known","missing"]""");

        await ShouldBe(response, HttpStatusCode.OK, "application/json",
            $$"""[{"id":"known","name":"known","classificationId":"{{Building}}","classificationName":"","properties":[],"version":0,"status":"active","archivedAt":null,"archivedBy":null}]""");
    }

    [Fact]
    public async Task Classifications_AreTheWritableOnes_WithTheirGuidelineName()
    {
        GrantWrite();
        app.Reconstruction.GetClassificationSummariesAsync(Arg.Any<CancellationToken>())
            .Returns([new ClassificationSummary(Building, "Building", "IBPDI"), new ClassificationSummary("other", "Other", "IBPDI")]);

        using var response = await SendAsync("GET", $"/api/Classifications/usecase/{UseCaseId}");

        await ShouldBe(response, HttpStatusCode.OK, "application/json",
            $$"""{"classifications":[{"id":"{{Building}}","name":"Building","guidelineName":"IBPDI"}]}""");
    }

    // ── Route binding ────────────────────────────────────────────────────────

    [Fact]
    public async Task RouteIds_WinOverConflictingQueryValues()
    {
        Seed("route-instance");
        Seed("query-instance");
        GrantWrite();
        const string otherUseCase = "99999999-9999-9999-9999-999999999999";

        using var response = await SendAsync("GET",
            $"/{UseCaseId}/Instances/route-instance?instanceId=query-instance&useCaseId={otherUseCase}");

        await ShouldBe(response, HttpStatusCode.OK, "application/json",
            $$"""{"id":"route-instance","name":"route-instance","classificationId":"{{Building}}","classificationName":"","properties":[],"version":0,"status":"active","archivedAt":null,"archivedBy":null}""");
    }

    [Fact]
    public async Task DeletingAnInstance_UsesTheRouteId_NotTheQueryValue()
    {
        Seed("delete-route-instance");
        Seed("delete-query-instance");
        GrantWrite();

        using var response = await SendAsync("DELETE", $"/{UseCaseId}/Instances/delete-route-instance?instanceId=delete-query-instance");

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        RecordingOutbox.Body<NodeDeleted>(app.Outbox.Saved.ShouldHaveSingleItem()).NodeId.ShouldBe("delete-route-instance");
    }

    // ── Guideline content as the clients see it ──────────────────────────────

    // Clients pick input widgets by the property type names and the storage type, so these answers
    // are part of the API.

    [Fact]
    public async Task AClassification_IsAnsweredWithItsPropertySets_PropertyTypes_StorageTypes_AndOfferedEnumValues()
    {
        GrantPerProperty();
        app.Reconstruction.GetClassificationAsync(Building, Arg.Any<CancellationToken>()).Returns(GuidelineContents.EveryKind(Building));

        using var response = await SendAsync("GET", $"/api/Classifications/usecase/{UseCaseId}/classification/{Uri.EscapeDataString(Building)}");

        // One property set per classification property that has one, the others collected under
        // NoPropertySet; a preselected enum item narrows the enum values to its own. A property
        // without identifier can have no right.
        await ShouldBe(response, HttpStatusCode.OK, "application/json", $$"""
            {"id":"{{Building}}","name":"Building","right":"Read","propertySets":[
              {"id":"common","name":"Common","properties":[
                {"id":"status","name":"Status","value":"","storageType":"String","right":"Write","propertyType":"PropertyEnum","enumValues":[{"id":"de","name":"Neu"},{"id":"en","name":"New"}]}],"right":"Write"},
              {"id":"common","name":"Common","properties":[
                {"id":"material","name":"Material","value":"","storageType":"String","right":"Write","propertyType":"PropertyEnum","enumValues":[{"id":"de","name":"Holz"},{"id":"de","name":"Metall"}]}],"right":"Write"},
              {"id":"dimensions","name":"Dimensions","properties":[
                {"id":"height","name":"Height","value":"","storageType":"Real","right":"Read","propertyType":"PropertySimple","enumValues":[]}],"right":"Read"},
              {"id":"NoPropertySet","name":"NoPropertySet","properties":[
                {"id":"width","name":"Width","value":"","storageType":"Integer","right":"Write","propertyType":"PropertySimple","enumValues":[]},
                {"id":"future","name":"Future","value":"","storageType":"Boolean","right":"Write","propertyType":"PropertySimple","enumValues":[]},
                {"id":"","name":"","value":"","storageType":"String","right":"None","propertyType":"PropertySimple","enumValues":[]}],"right":"Write"},
              {"id":"dimensions","name":"Dimensions","properties":[
                {"id":"zone","name":"Zone","value":"","storageType":"Date","right":"Write","propertyType":"PropertyTree","enumValues":[]}],"right":"Write"},
              {"id":"common","name":"Common","properties":[
                {"id":"level","name":"Level","value":"","storageType":"String","right":"Write","propertyType":"PropertySuperEnum","enumValues":[]}],"right":"Write"}]}
            """);
    }

    [Fact]
    public async Task TheMetadataOfAnInstance_HasThePropertyTypes_StorageTypes_AllEnumValues_AndTheBoundsThatApply()
    {
        Seed("with-values", new Dictionary<string, string> { ["status"] = "Neu", ["height"] = "42" }, new Dictionary<string, string> { ["status"] = "app-excel-importer/Rooms.xlsx" });
        GrantPerProperty();
        app.Reconstruction.GetClassificationAsync(Building, Arg.Any<CancellationToken>()).Returns(GuidelineContents.EveryKind(Building));

        using var response = await SendAsync("POST", $"/{UseCaseId}/Instances/metadata", """["with-values"]""");

        // A simple assignment's bounds win as a whole (height has no lower bound), a plain assignment
        // leaves the property's own (width); a classification property without property is left out.
        await ShouldBe(response, HttpStatusCode.OK, "application/json", $$"""
            [{"id":"with-values","name":"with-values","classificationId":"{{Building}}","classificationName":"Building","properties":[
              {"id":"status","name":"Status","value":"Neu","source":"app-excel-importer/Rooms.xlsx","propertySetName":"Common","isReadOnly":false,"storageType":"String","propertyType":"PropertyEnum","enumValues":[{"id":"de","name":"Neu"},{"id":"en","name":"New"},{"id":"de","name":"Alt"}],"min":null,"max":null},
              {"id":"material","name":"Material","value":"","source":null,"propertySetName":"Common","isReadOnly":false,"storageType":"String","propertyType":"PropertyEnum","enumValues":[{"id":"de","name":"Holz"},{"id":"de","name":"Metall"}],"min":null,"max":null},
              {"id":"height","name":"Height","value":"42","source":null,"propertySetName":"Dimensions","isReadOnly":true,"storageType":"Real","propertyType":"PropertySimple","enumValues":[],"min":null,"max":"50"},
              {"id":"width","name":"Width","value":"","source":null,"propertySetName":"","isReadOnly":false,"storageType":"Integer","propertyType":"PropertySimple","enumValues":[],"min":"1","max":"9"},
              {"id":"zone","name":"Zone","value":"","source":null,"propertySetName":"Dimensions","isReadOnly":false,"storageType":"Date","propertyType":"PropertyTree","enumValues":[],"min":null,"max":null},
              {"id":"level","name":"Level","value":"","source":null,"propertySetName":"Common","isReadOnly":false,"storageType":"String","propertyType":"PropertySuperEnum","enumValues":[],"min":null,"max":null},
              {"id":"future","name":"Future","value":"","source":null,"propertySetName":"","isReadOnly":false,"storageType":"Boolean","propertyType":"PropertySimple","enumValues":[],"min":null,"max":null}],
              "version":0,"status":"active","archivedAt":null,"archivedBy":null}]
            """);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private void GrantNothing()
    {
        app.AccessRights.ReturnsRights(new List<AccessRight>());
        app.UserGroups.GetUserGroupIdsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new List<string>());
    }

    private void GrantRead()
    {
        app.AccessRights.ReturnsRights(
        [
            new AccessRight
            {
                UseCaseId = UseCase,
                UserGroupId = Guid.Parse(UserGroupId),
                ClassificationIdentifier = Building,
                Right = PropertyRight.Read
            }
        ]);
        app.UserGroups.GetUserGroupIdsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new List<string> { UserGroupId });
    }

    private void GrantWrite()
    {
        app.AccessRights.ReturnsRights(
        [
            new AccessRight
            {
                UseCaseId = UseCase,
                UserGroupId = Guid.Parse(UserGroupId),
                ClassificationIdentifier = Building,
                Right = PropertyRight.Write
            }
        ]);
        app.UserGroups.GetUserGroupIdsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new List<string> { UserGroupId });
    }

    /// <summary>
    /// Grants write on each property of <see cref="Building"/> in
    /// <see cref="GuidelineContents.EveryKind"/>, except <c>height</c>, which is read-only.
    /// </summary>
    private void GrantPerProperty()
    {
        AccessRight Right(string propertyId, PropertyRight right) => new()
        {
            UseCaseId = UseCase,
            UserGroupId = Guid.Parse(UserGroupId),
            ClassificationIdentifier = Building,
            PropertyIdentifier = propertyId,
            Right = right
        };

        app.AccessRights.ReturnsRights(
        [
            Right("status", PropertyRight.Write),
            Right("material", PropertyRight.Write),
            Right("height", PropertyRight.Read),
            Right("width", PropertyRight.Write),
            Right("zone", PropertyRight.Write),
            Right("level", PropertyRight.Write),
            Right("future", PropertyRight.Write)
        ]);
        app.UserGroups.GetUserGroupIdsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new List<string> { UserGroupId });
    }

    /// <summary>Stores the metadata row of an instance of <see cref="Building"/> the use case holds, once per app.</summary>
    private void Seed(string id, Dictionary<string, string>? properties = null, Dictionary<string, string>? sources = null)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InstanceServiceDbContext>();
        if (db.InstanceMetadata.Find(id) is not null)
            return;

        db.InstanceMetadata.Add(new InstanceMetaData { Id = id, Name = id, ClassificationId = Building, Properties = properties ?? [], Sources = sources ?? [] });
        db.InstanceMemberships.Add(new InstanceMembership { InstanceId = id, UseCaseId = UseCase });
        db.SaveChanges();
    }

    private Task<HttpResponseMessage> SendAsync(string method, string url, string? body = null) =>
        app.AuthenticatedClient.SendAsync(new HttpRequestMessage(new HttpMethod(method), url)
        {
            Content = body is null ? null : new StringContent(body, Encoding.UTF8, "application/json")
        }, Cancellation);

    private async Task ShouldBe(HttpResponseMessage response, HttpStatusCode status, string? mediaType, string body)
    {
        response.StatusCode.ShouldBe(status);
        (response.Content.Headers.ContentType?.MediaType).ShouldBe(mediaType);
        var actual = await response.Content.ReadAsStringAsync(Cancellation);
        if (mediaType is not null && mediaType.EndsWith("json", StringComparison.Ordinal))
            JsonSerializer.Serialize(JsonDocument.Parse(actual)).ShouldBe(JsonSerializer.Serialize(JsonDocument.Parse(body)));
        else
            actual.ShouldBe(body);
    }
}
