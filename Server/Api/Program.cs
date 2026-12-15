// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Api.Messaging;
using Gaeco.Instance.Api.Telemetry;
using Gaeco.Instance.Api.Extensions.ServiceExtensions;
using Gaeco.Instance.Api.Hubs;
using Gaeco.Instance.Api.Mapping;
using Gaeco.Instance.Api.Messaging.Consumers;
using Gaeco.Instance.Api.Middleware;
using Gaeco.Instance.Api.Options;
using Gaeco.Instance.Api.Services;
using Gaeco.Instance.Api.Utilities;
using Gaeco.Instance.Api.Utilities.Interfaces;
using Gaeco.Instance.Api.Utilities.Provider;
using Gaeco.Instance.Infrastructure;
using Gaeco.Instance.Infrastructure.Options;
using Gaeco.Instance.Infrastructure.Repositories;
using Gaeco.Instance.Domain.Repositories;
using Gaeco.Access.Projection;
using Gaeco.Guideline.Projection;
using Gaeco.Ontology.Projection;
using Gaeco.UseCase.Projection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Gaeco.Instance.Domain.Models;
using System.Reflection;
using Throw;

var builder = WebApplication.CreateBuilder(args);
ConfigurationManager configuration = builder.Configuration;

TelemetryOptions? telOpts = configuration.GetSection("OpenTelemetry").Get<TelemetryOptions>();
telOpts.ThrowIfNull("OpenTelemetry configuration is missing");
builder.AddMonitoring(telOpts, Assembly.GetExecutingAssembly());

// Add options and other services
builder.Services.AddOptions<PostgresOptions>()
    .Bind(builder.Configuration.GetSection(PostgresOptions.Postgres))
    .ValidateDataAnnotations();
builder.Services.AddOptions<GremlinOptions>()
    .Bind(builder.Configuration.GetSection(GremlinOptions.SectionName))
    .ValidateDataAnnotations();
builder.Services.AddOptions<KafkaOptions>()
    .Bind(builder.Configuration.GetSection(KafkaOptions.Kafka))
    .Configure(options => options.ReadClient(builder.Configuration))
    .ValidateDataAnnotations()
    // The broker accepts only logged-in apps: a missing login fails the start, not the first read.
    .ValidateOnStart();

// DTO mappings are source generated (Mapperly, see Mapping/ApiMapper); the graph mapper resolves
// classification and guideline names.
builder.Services.AddScoped<IGraphMapper, GraphMapper>();

// Guideline projection (Gaeco.Guideline.Projection): its hosted consumer keeps the guidelines in
// this service's database. The package reads no configuration, so it gets the broker address and
// the login of KafkaOptions here (a missing address fails the start).
KafkaOptions kafkaOpts = KafkaOptions.Read(configuration);
builder.Services.AddGuidelineProjection<InstanceServiceDbContext>(o =>
{
    o.ConsumerGroup = kafkaOpts.ConsumerGroup("guideline");
    o.BootstrapServers = kafkaOpts.Address;
    o.ConfigureKafka = kafkaOpts.ApplyLogin;
});
builder.Services.AddGuidelineProjectionHandler<InstanceDeactivationHandler>();
builder.Services.AddScoped<IGuidelineReconstructionService, GuidelineReconstructionService>();

// Ontology projection (Gaeco.Ontology.Projection): classes, hierarchy, predicates and relations of
// all ontologies in this service's database, read through IOntologyCatalog. The provider keeps the
// hierarchy and the labels in memory until the projection changes.
builder.Services.AddOntologyProjection<InstanceServiceDbContext>(o =>
{
    o.ConsumerGroup = kafkaOpts.ConsumerGroup("ontology");
    o.BootstrapServers = kafkaOpts.Address;
    o.ConfigureKafka = kafkaOpts.ApplyLogin;
});
builder.Services.AddSingleton<OntologyCache>();
builder.Services.AddScoped<IOntologyProvider, OntologyProvider>();

// Access projection (Gaeco.Access.Projection): the user groups and the rights of every group per
// use case, classification and property in this service's database. A request resolves the
// caller's groups from the groups claim of its token and reads their rights in its use case there.
builder.Services.AddAccessProjection<InstanceServiceDbContext>(o =>
{
    o.ConsumerGroup = kafkaOpts.ConsumerGroup("access");
    o.BootstrapServers = kafkaOpts.Address;
    o.ConfigureKafka = kafkaOpts.ApplyLogin;
});
builder.Services.AddScoped<IUserGroupProvider, UserGroupProvider>();
builder.Services.AddScoped<IAccessRightsProvider, AccessRightsProvider>();

// Use case projection (Gaeco.UseCase.Projection): name and description of every use case in this
// service's database, read through IUseCaseCatalog.
builder.Services.AddUseCaseProjection<InstanceServiceDbContext>(o =>
{
    o.ConsumerGroup = kafkaOpts.ConsumerGroup("usecase");
    o.BootstrapServers = kafkaOpts.Address;
    o.ConfigureKafka = kafkaOpts.ApplyLogin;
});
builder.Services.AddScoped<IUseCaseProvider, UseCaseProvider>();

// The use cases assigned to the service in PlatformConfig: the state topics the broker lists for its
// login, asked on demand. A route naming any other use case is refused (AssignedUseCaseCheck).
builder.Services.AddSingleton<IAssignedUseCases, AssignedUseCases>();

// The use cases tell the state topic reader which topics to read: the handler reports every upserted
// and deleted use case to it and records a deleted one with the projection; the reader stops reading
// a deleted use case and takes its instances out in steps, also after a restart.
builder.Services.AddUseCaseProjectionHandler<UseCaseCleanupHandler>();
builder.Services.AddScoped<IDeletedUseCaseStore, DeletedUseCaseStore>();
builder.Services.AddSingleton<StateTopicUseCases>();
builder.Services.AddSingleton<UseCaseGraphRemoval>();
builder.Services.AddSingleton<UseCaseCleanup>();

builder.Services.AddHttpClient();
builder.Services.AddScoped<IInstanceRepository, GremlinInstanceRepository>();

// REST endpoints (FastEndpoints) and their OpenAPI document.
builder.Services.AddApiEndpoints(configuration);

builder.Services.AddDataAccess();

#region CORS

// Conditionally configure CORS based on the environment
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAllOrigins",
        builder => builder
            .AllowAnyOrigin()  // Allowing any origin
            .AllowAnyMethod()   // Allowing any HTTP method
            .AllowAnyHeader()); // Allowing any header
});

#endregion CORS

builder.Services.AddMemoryCache();
builder.Services.AddScoped<IAccessRightHelper, AccessRightHelper>();
builder.Services.AddTransient<ICypherToLinqTranslator, CypherToLinqTranslator>();

// The read side of the graph: the parked relations, the read positions and the rules of a reader of
// the current-state topics.
builder.Services.AddScoped<IGraphEventStore, GraphEventStore>();
builder.Services.AddScoped<IDeactivatedClassificationStore, DeactivatedClassificationStore>();
builder.Services.AddScoped<IConsumerCheckpointStore, ConsumerCheckpointStore>();
builder.Services.AddScoped<IGraphEventApplier, GraphEventApplier>();
builder.Services.AddSingleton<IBatchAppliedNotifier, BatchAppliedNotifier>();

// The write side: an edit is recorded in the outbox in the transaction of its request and answered at
// once; the worker publishes it to the inbox. The event router echoes it on the state topic.
builder.Services.AddSingleton<IGraphInboxProducer, GraphInboxProducer>();
builder.Services.AddScoped<IGraphOutboxStore, GraphOutboxStore>();
builder.Services.AddScoped<IGraphChangeWriter, GraphChangeWriter>();
builder.Services.AddSingleton<GraphOutboxSignal>();
builder.Services.AddSingleton<GraphOutboxProgress>();
builder.Services.AddHostedService<GraphOutboxWorker>();

// Graph change notifications. Writers only queue a use case ID, the worker coalesces the
// queue and tells the clients of that use case to refetch.
builder.Services.AddSignalR();
builder.Services.AddSingleton<GraphChangeNotifier>();
builder.Services.AddSingleton<IGraphChangeNotifier>(sp => sp.GetRequiredService<GraphChangeNotifier>());
builder.Services.AddHostedService<GraphChangeBroadcastWorker>();

// Where the nodes lie on the boards of the graph view: this module's own data, in its database,
// announced on the graph hub as soon as it is saved.
builder.Services.AddScoped<INodePositionStore, NodePositionStore>();
builder.Services.AddScoped<INodePositionService, NodePositionService>();
builder.Services.AddSingleton<PositionChangeNotifier>();
builder.Services.AddSingleton<IPositionChangeNotifier>(sp => sp.GetRequiredService<PositionChangeNotifier>());
builder.Services.AddHostedService<PositionBroadcastWorker>();

#region Application services

// What the endpoints call: one service per feature, resolved in the scope of the request.
builder.Services.AddScoped<IInstanceMetadataService, InstanceMetadataService>();
// Updates and deletes respect the edit locks of the navigation view.
builder.Services.Configure<InstanceLockOptions>(configuration.GetSection(InstanceLockOptions.Section));
builder.Services.TryAddSingleton(TimeProvider.System);
builder.Services.AddScoped<IInstanceLockService, InstanceLockService>();
builder.Services.AddScoped<InstanceManagementService>();
builder.Services.AddScoped<IInstanceManagementService>(sp => new LockingInstanceManagementService(
    sp.GetRequiredService<InstanceManagementService>(), sp.GetRequiredService<IInstanceLockService>()));
builder.Services.AddScoped<IRelationService, RelationService>();
builder.Services.AddScoped<IClassificationService, ClassificationService>();
builder.Services.AddScoped<IGraphService, GraphService>();
builder.Services.AddScoped<IOntologyRelationService, OntologyRelationService>();
builder.Services.AddScoped<IUseCaseService, UseCaseService>();
builder.Services.AddScoped<IDeactivatedInstanceService, DeactivatedInstanceService>();
builder.Services.AddScoped<INavigationRepository, NavigationRepository>();
builder.Services.AddScoped<INavigationService, NavigationService>();
builder.Services.AddScoped<IClassificationSchemaService, ClassificationSchemaService>();

#endregion Application services

#region Kafka

// The reader of the state topics: it reads the topic of every use case the use case projection
// reports that is assigned to the service, resumes each from the checkpoint stored in this service's
// database and rebuilds it by mark and sweep. The access, guideline, ontology and use case consumers
// are registered by the projections above.
builder.Services.AddScoped<GraphChangesHandler>();
builder.Services.AddSingleton<GraphChangesProgress>();
builder.Services.AddSingleton<RebuildChanges>();
builder.Services.AddHostedService<GraphChangesConsumer>();

#endregion Kafka

#region Memory

// Gives the memory of a large piece of work back to the system once the service is quiet again.
builder.Services.AddHostedService<IdleMemoryTrimmer>();

#endregion Memory

#region Consumption progress

// Tells the clients how far the projections and the graph changes consumer are behind, so that
// they can show that data is still arriving after an upload or an import.
builder.Services.AddSingleton<ConsumptionProgress>();
builder.Services.AddHostedService<ProgressBroadcastWorker>();

#endregion Consumption progress

#region Authentication
builder.Services.AddKeycloakAuthentication();

// The client (the audience of the tokens) and the role of an admin are checked at the start, so that a
// missing one fails the start rather than every request.
builder.Services.AddOptions<KeycloakOptions>()
    .Bind(configuration.GetSection(KeycloakOptions.Keycloak))
    .Configure(options => options.ClientId = configuration[KeycloakOptions.ClientIdKey])
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddAdminAuthorization();

#endregion

var app = builder.Build();

// Catches anything that escapes an endpoint so no caller ever sees a raw stack trace.
app.UseMiddleware<ExceptionHandlingMiddleware>();

// Use CORS if configured
app.UseCors("AllowAllOrigins");

// Configure the HTTP request pipeline.
// Respect reverse proxy headers (Traefik) for scheme/host
var fwdOptions = new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedHost | ForwardedHeaders.XForwardedProto
};
fwdOptions.KnownIPNetworks.Clear();
fwdOptions.KnownProxies.Clear();
app.UseForwardedHeaders(fwdOptions);

app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();
app.UseApiEndpoints();
app.MapHealthChecks("/health");

// Unauthenticated, see GraphHub: use case, node, event and batch IDs and board positions, no instance data.
app.MapHub<GraphHub>("/hubs/graph");

// Unauthenticated by design, see ProgressHub: counts and IDs only.
app.MapHub<ProgressHub>("/hubs/progress");

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<InstanceServiceDbContext>();
    // The endpoint tests swap in a non-relational provider, which has no migrations.
    if (db.Database.IsRelational())
        await db.Database.MigrateAsync();
}

await app.RunAsync();

/// <summary>Entry point; public so that the endpoint tests can host the app.</summary>
public partial class Program;
