// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using FastEndpoints;
using FastEndpoints.Swagger;
using Gaeco.Instance.Api.Endpoints;
using NJsonSchema;
using NJsonSchema.Generation;
using NSwag;
using NSwag.AspNetCore;
using System.Text.Json.Serialization;

namespace Gaeco.Instance.Api.Extensions.ServiceExtensions;

/// <summary>
/// Provides extension methods for adding API and middleware services to the application.
/// This category includes the configuration of web API-specific services, such as setting up the endpoints, CORS policies, API versioning, Swagger, and more.
/// </summary>
public static class ApiServicesExtensions
{
    private const string EndpointRequestNamespace = FullTypeNameSchemaNameGenerator.SchemaPrefix + "Api.Endpoints.";

    /// <summary>
    /// Adds the FastEndpoints endpoints and their OpenAPI document (served at <c>/swagger/v1/swagger.json</c>).
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="config">The configuration containing the Keycloak settings.</param>
    /// <returns>The <see cref="IServiceCollection"/> so that additional calls can be chained.</returns>
    public static IServiceCollection AddApiEndpoints(this IServiceCollection services, IConfiguration config)
    {
        var authority = $"{config["Keycloak:ServerUrl"]}/realms/{config["Keycloak:Realm"]}";
        var scopes = new Dictionary<string, string> { { "openid", "" }, { "profile", "" }, { "email", "" } };

        services.AddFastEndpoints();
        services.SwaggerDocument(o =>
        {
            // Tags are set per endpoint; the generated clients are grouped by them.
            o.AutoTagPathSegmentIndex = 0;
            // Full type names as schema names, as before (CustomSchemaIds(type => type.ToString())).
            o.ShortSchemaNames = false;
            o.EnableJWTBearerAuth = false;
            // Route/query-only request DTOs are no schemas of their own.
            o.RemoveEmptyRequestSchema = true;
            // Enums are strings on the wire.
            o.SerializerSettings = json => json.Converters.Add(new JsonStringEnumConverter());
            o.DocumentSettings = s =>
            {
                s.DocumentName = "v1";
                s.Title = "Gaeco.Instance.Api";
                s.Version = "1.0";
                s.SchemaSettings.SchemaNameGenerator = new FullTypeNameSchemaNameGenerator();
                s.SchemaSettings.TypeNameGenerator = new KeepFullTypeNameGenerator();
                s.SchemaSettings.SchemaProcessors.Add(new EnumVarNamesSchemaProcessor());
                // The endpoint request classes only wrap route values and the body; the body has its own schema.
                s.PostProcess = document =>
                {
                    foreach (var name in document.Components.Schemas.Keys.Where(k => k.StartsWith(EndpointRequestNamespace, StringComparison.Ordinal)).ToList())
                        document.Components.Schemas.Remove(name);

                    // The former GetInstance action took (instanceId, useCaseId), FastEndpoints orders path
                    // parameters by the route. Keep the old order: generated clients take them positionally.
                    foreach (var operation in document.Operations.Where(o => o.Operation.OperationId == "GetInstance"))
                    {
                        var parameters = operation.Operation.Parameters.OrderBy(p => p.Name == "instanceId" ? 0 : 1).ToList();
                        operation.Operation.Parameters.Clear();
                        foreach (var parameter in parameters)
                            operation.Operation.Parameters.Add(parameter);
                    }
                };
                s.AddAuth("oauth2", new OpenApiSecurityScheme
                {
                    Type = OpenApiSecuritySchemeType.OAuth2,
                    Flows = new OpenApiOAuthFlows
                    {
                        Implicit = new OpenApiOAuthFlow
                        {
                            AuthorizationUrl = $"{authority}/protocol/openid-connect/auth",
                            TokenUrl = $"{authority}/protocol/openid-connect/token",
                            Scopes = scopes
                        },
                        // Machine-to-machine callers (e.g. an MCP gateway consuming this spec) authenticate
                        // with a Keycloak service account instead of a browser login. Declaring the flow lets
                        // spec-driven clients discover the token endpoint on their own.
                        ClientCredentials = new OpenApiOAuthFlow
                        {
                            TokenUrl = $"{authority}/protocol/openid-connect/token",
                            Scopes = scopes
                        }
                    }
                });
            };
        });

        return services;
    }

    /// <summary>
    /// Maps the FastEndpoints endpoints with the JSON conventions the API always had (camelCase,
    /// enums as strings) and serves the OpenAPI document and Swagger UI under <c>/swagger</c>.
    /// </summary>
    /// <param name="app">The <see cref="WebApplication"/>.</param>
    public static WebApplication UseApiEndpoints(this WebApplication app)
    {
        app.UseFastEndpoints(c =>
        {
            c.Serializer.Options.Converters.Add(new JsonStringEnumConverter());
            // A route naming a use case not assigned to the service is refused before its endpoint runs.
            c.Endpoints.Configurator = endpoint => endpoint.PreProcessor<AssignedUseCaseCheck>(Order.Before);
        });

        app.UseSwaggerGen(
            documentSettings =>
            {
                // Respect reverse proxy headers (Traefik) for the server URL in the document.
                documentSettings.PostProcess = (document, request) =>
                {
                    var scheme = request.Headers["X-Forwarded-Proto"].FirstOrDefault() ?? request.Scheme;
                    var host = request.Headers["X-Forwarded-Host"].FirstOrDefault() ?? request.Host.Value;
                    var basePath = request.Headers["X-Forwarded-Prefix"].FirstOrDefault() ?? request.PathBase.Value ?? string.Empty;

                    document.Servers.Clear();
                    document.Servers.Add(new OpenApiServer { Url = $"{scheme}://{host}{basePath}" });
                };
            });

        return app;
    }

    /// <summary>
    /// Names schemas by their full type name (nested types with <c>+</c>), like Swashbuckle's
    /// <c>type.ToString()</c> did, so regenerated clients keep their model names.
    /// The namespaces moved from <c>InstanceService.*</c> to <c>Gaeco.Instance.*</c>; the schema names keep
    /// the former prefix, because they are part of the API contract (InstanceService_Api_Dto_* in generated
    /// clients). Changing them is a separate, breaking change for every generated client.
    /// </summary>
    private sealed class FullTypeNameSchemaNameGenerator : ISchemaNameGenerator
    {
        public const string SchemaPrefix = "InstanceService.";
        private const string NamespacePrefix = "Gaeco.Instance.";

        /// <summary>
        /// Types published under a fixed schema name. Generated clients import the storage type as
        /// <c>Guideline_Model_Enums_StorageType</c>.
        /// </summary>
        private static readonly Dictionary<Type, string> KeptNames = new()
        {
            [typeof(Gaeco.Instance.Domain.Models.Enums.StorageType)] = "Guideline.Model.Enums.StorageType"
        };

        public string Generate(Type type) =>
            KeptNames.GetValueOrDefault(type) ?? type.ToString().Replace(NamespacePrefix, SchemaPrefix, StringComparison.Ordinal);
    }

    /// <summary>
    /// Keeps the full type name as the schema key. NJsonSchema's default generator would strip the
    /// namespace again.
    /// </summary>
    private sealed class KeepFullTypeNameGenerator : ITypeNameGenerator
    {
        public string Generate(JsonSchema schema, string? typeNameHint, IEnumerable<string> reservedTypeNames)
        {
            var name = string.IsNullOrEmpty(typeNameHint) ? "Anonymous" : typeNameHint;
            var reserved = reservedTypeNames as ICollection<string> ?? reservedTypeNames.ToList();
            if (!reserved.Contains(name))
                return name;

            for (var i = 2; ; i++)
            {
                if (!reserved.Contains(name + i))
                    return name + i;
            }
        }
    }

    /// <summary>
    /// Adds the enumeration names as <c>x-enum-varnames</c> (used by NSwag client generators).
    /// </summary>
    private sealed class EnumVarNamesSchemaProcessor : ISchemaProcessor
    {
        public void Process(SchemaProcessorContext context)
        {
            var type = context.ContextualType.Type;
            if (!type.IsEnum)
                return;

            context.Schema.ExtensionData ??= new Dictionary<string, object?>();
            context.Schema.ExtensionData.TryAdd("x-enum-varnames", Enum.GetNames(type));
        }
    }
}
