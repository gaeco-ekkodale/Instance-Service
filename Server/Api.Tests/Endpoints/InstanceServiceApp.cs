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
using Gaeco.Access.Projection;
using Gaeco.Guideline.Projection;
using Gaeco.Ontology.Projection;
using Gaeco.UseCase.Projection;
using Gaeco.Instance.Api.Messaging;
using Gaeco.Instance.Api.Services;
using Gaeco.Instance.Api.Tests.TestData;
using Gaeco.Instance.Api.Utilities;
using Gaeco.Instance.Api.Utilities.Provider;
using Gaeco.Instance.Infrastructure;
using Gaeco.Instance.Domain.Repositories;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using NSubstitute.ClearExtensions;
using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;

namespace Gaeco.Instance.Api.Tests.Endpoints;

/// <summary>
/// The whole API in memory: the real endpoints and application services, with the graph store,
/// the access rights, the use cases, the use cases assigned in Kafka, Keycloak, the guideline/ontology lookups and the node positions replaced by substitutes, the
/// Postgres database by the in-memory provider and the Kafka/background workers removed.
/// Tokens are signed with a local key instead of Keycloak's.
/// </summary>
public class InstanceServiceApp : AppFixture<Program>
{
    private const string Issuer = "https://keycloak.test/realms/gaeco";

    /// <summary>The service's client (appsettings.Development.json), the audience the API requires.</summary>
    private const string Audience = "core-instance";
    private static readonly SymmetricSecurityKey SigningKey =
        new(Encoding.UTF8.GetBytes("instance-service-endpoint-tests-signing-key-0123456789"));

    // FastEndpoints builds the host once per fixture type and hands it to every fixture instance
    // (one per test class), so the substitutes it was configured with are shared the same way.
    private static readonly IInstanceRepository SharedInstances = Substitute.For<IInstanceRepository>();
    private static readonly IAccessRightsProvider SharedAccessRights = Substitute.For<IAccessRightsProvider>();
    private static readonly IUserGroupProvider SharedUserGroups = Substitute.For<IUserGroupProvider>();
    private static readonly IUseCaseProvider SharedUseCases = Substitute.For<IUseCaseProvider>();
    private static readonly IOntologyProvider SharedOntology = Substitute.For<IOntologyProvider>();
    private static readonly IGuidelineReconstructionService SharedReconstruction = Substitute.For<IGuidelineReconstructionService>();
    private static readonly IDeactivatedInstanceService SharedDeactivated = Substitute.For<IDeactivatedInstanceService>();
    private static readonly INodePositionStore SharedPositions = Substitute.For<INodePositionStore>();
    private static readonly IAssignedUseCases SharedAssignedUseCases = Substitute.For<IAssignedUseCases>();

    /// <summary>Contains every use case.</summary>
    private static readonly IReadOnlySet<Guid> EveryUseCase = Every();

    public IInstanceRepository Instances => SharedInstances;
    public IAccessRightsProvider AccessRights => SharedAccessRights;
    public IUserGroupProvider UserGroups => SharedUserGroups;
    public IUseCaseProvider UseCases => SharedUseCases;
    public IOntologyProvider Ontology => SharedOntology;
    public IGuidelineReconstructionService Reconstruction => SharedReconstruction;
    public IDeactivatedInstanceService Deactivated => SharedDeactivated;
    public INodePositionStore Positions => SharedPositions;

    /// <summary>The use cases assigned to the service; every use case unless a test says otherwise.</summary>
    public IAssignedUseCases AssignedUseCases => SharedAssignedUseCases;

    /// <summary>The outbox of the graph changes.</summary>
    internal RecordingOutbox Outbox => (RecordingOutbox)Services.GetRequiredService<IGraphOutboxStore>();

    /// <summary>The announcements of saved places, left in the queue as the broadcast worker is removed.</summary>
    public PositionChangeNotifier PositionNotifier => Services.GetRequiredService<PositionChangeNotifier>();

    /// <summary>A client sending a valid bearer token.</summary>
    public HttpClient AuthenticatedClient { get; private set; } = null!;

    protected override void ConfigureApp(IWebHostBuilder a)
    {
        // appsettings.Development.json carries a complete local configuration.
        a.UseEnvironment("Development");
    }

    protected override void ConfigureServices(IServiceCollection s)
    {
        // Kafka consumers and background workers, including the consumers of the access, guideline,
        // ontology and use case projections; their content comes from the substitutes.
        s.RemoveAll<IHostedService>(typeof(Program).Assembly);
        s.RemoveAll<IHostedService>(typeof(IAccessCatalog).Assembly);
        s.RemoveAll<IHostedService>(typeof(IGuidelineCatalog).Assembly);
        s.RemoveAll<IHostedService>(typeof(IOntologyCatalog).Assembly);
        s.RemoveAll<IHostedService>(typeof(IUseCaseCatalog).Assembly);

        // EF Core 9+ keeps the provider configuration in IDbContextOptionsConfiguration<T>.
        s.RemoveAll<IDbContextOptionsConfiguration<InstanceServiceDbContext>>();
        s.RemoveAll<DbContextOptions<InstanceServiceDbContext>>();
        s.RemoveAll<InstanceServiceDbContext>();
        var databaseName = $"endpoint-tests-{Guid.NewGuid()}";
        s.AddDbContext<InstanceServiceDbContext>(o => o
            .UseInMemoryDatabase(databaseName)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));

        s.Replace(ServiceDescriptor.Singleton(Instances));
        s.Replace(ServiceDescriptor.Singleton(AccessRights));
        s.Replace(ServiceDescriptor.Singleton(UserGroups));
        s.Replace(ServiceDescriptor.Singleton(UseCases));
        s.Replace(ServiceDescriptor.Singleton(Ontology));
        s.Replace(ServiceDescriptor.Singleton(Reconstruction));
        s.Replace(ServiceDescriptor.Singleton(Deactivated));
        s.Replace(ServiceDescriptor.Singleton(Positions));
        s.Replace(ServiceDescriptor.Singleton(AssignedUseCases));
        s.Replace(ServiceDescriptor.Singleton<IGraphOutboxStore>(new RecordingOutbox()));

        s.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, o =>
        {
            o.Authority = null;
            o.Configuration = new OpenIdConnectConfiguration { Issuer = Issuer };
            o.TokenValidationParameters.ValidIssuer = Issuer;
            o.TokenValidationParameters.IssuerSigningKey = SigningKey;
        });
    }

    protected override ValueTask SetupAsync()
    {
        AuthenticatedClient = CreateClient(c =>
            c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token()));
        return ValueTask.CompletedTask;
    }

    protected override ValueTask TearDownAsync()
    {
        AuthenticatedClient.Dispose();
        return ValueTask.CompletedTask;
    }

    /// <summary>Clears what the previous test configured on the substitutes.</summary>
    public void Reset()
    {
        Instances.ClearSubstitute();
        AccessRights.ClearSubstitute();
        UserGroups.ClearSubstitute();
        UseCases.ClearSubstitute();
        Ontology.ClearSubstitute();
        Reconstruction.ClearSubstitute();
        Deactivated.ClearSubstitute();
        Positions.ClearSubstitute();
        AssignedUseCases.ClearSubstitute();
        Outbox.Reset();

        AssignedUseCases.GetAsync(Arg.Any<CancellationToken>()).Returns(EveryUseCase);

        // A use case holds the instances whose membership the test stored.
        Instances.HeldBy(Arg.Any<Guid>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                using var scope = Services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<InstanceServiceDbContext>();
                var useCase = call.ArgAt<Guid>(0);
                var ids = call.ArgAt<IReadOnlyCollection<string>>(1);
                return Task.FromResult<IReadOnlySet<string>>(db.InstanceMemberships
                    .Where(member => member.UseCaseId == useCase && ids.Contains(member.InstanceId))
                    .Select(member => member.InstanceId)
                    .ToHashSet());
            });
        while (PositionNotifier.Reader.TryRead(out _)) { }
    }

    /// <summary>A signed token of the service's audience for user <c>user-1</c>.</summary>
    /// <param name="resourceAccess">The <c>resource_access</c> claim as JSON, e.g. the client roles; none if null.</param>
    /// <param name="audience">The <c>aud</c> claim; the service's client by default.</param>
    public static string Token(string? resourceAccess = null, string audience = Audience) =>
        new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: Issuer,
            audience: audience,
            claims: resourceAccess is null
                ? [new Claim("sub", "user-1")]
                : [new Claim("sub", "user-1"), new Claim("resource_access", resourceAccess, JsonClaimValueTypes.Json)],
            expires: DateTime.UtcNow.AddHours(1),
            signingCredentials: new SigningCredentials(SigningKey, SecurityAlgorithms.HmacSha256)));

    private static IReadOnlySet<Guid> Every()
    {
        var every = Substitute.For<IReadOnlySet<Guid>>();
        every.Contains(Arg.Any<Guid>()).Returns(true);
        return every;
    }

    /// <summary>A client sending a token with the given <c>resource_access</c> claim.</summary>
    /// <param name="resourceAccess">The claim as JSON.</param>
    public HttpClient ClientWith(string? resourceAccess) =>
        CreateClient(c => c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(resourceAccess)));
}

internal static class ServiceCollectionTestExtensions
{
    /// <summary>Removes the registrations of <typeparamref name="T"/> implemented in <paramref name="assembly"/>.</summary>
    public static void RemoveAll<T>(this IServiceCollection services, System.Reflection.Assembly assembly)
    {
        foreach (var descriptor in services.Where(d => d.ServiceType == typeof(T) && d.ImplementationType?.Assembly == assembly).ToList())
            services.Remove(descriptor);
    }
}
