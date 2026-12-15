// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Gaeco.Instance.Api.Authorization;
using Gaeco.Instance.Infrastructure.Options;


namespace Gaeco.Instance.Api.Extensions.ServiceExtensions
{
    /// <summary>
    /// Provides extension methods for IServiceCollection with topic: Authentication and Authorization
    /// </summary>
    public static class AuthExtensions
    {
        /// <summary>
        /// Bearer tokens of the realm for this service: issuer, signature, lifetime, and the service's client
        /// (<see cref="KeycloakOptions.Audience"/>) in <c>aud</c>. Configured from the registered
        /// <see cref="KeycloakOptions"/>.
        /// </summary>
        /// <param name="services">The service collection to which the services are added.</param>
        public static IServiceCollection AddKeycloakAuthentication(this IServiceCollection services)
        {
            services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
            services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
                .Configure<IOptions<KeycloakOptions>>((jwt, keycloak) =>
                {
                    jwt.RequireHttpsMetadata = false;
                    jwt.IncludeErrorDetails = true;
                    jwt.Authority = keycloak.Value.RealmUrl;
                    jwt.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidateAudience = true,
                        ValidAudience = keycloak.Value.Audience,
                        ValidateIssuerSigningKey = true,
                        ValidateIssuer = true,
                        ValidIssuer = keycloak.Value.RealmUrl,
                        ValidateLifetime = true,
                    };
                });

            return services;
        }

        /// <summary>
        /// Adds the policy <see cref="AdminPolicy.Name"/> of the admin endpoints: an authenticated
        /// caller whose access token carries <see cref="KeycloakOptions.AdminRole"/> among the roles of
        /// <see cref="KeycloakOptions.ClientId"/>.
        /// </summary>
        /// <param name="services">The service collection to which the services are added.</param>
        public static IServiceCollection AddAdminAuthorization(this IServiceCollection services)
        {
            services.AddSingleton<IAuthorizationHandler, AdminAuthorizationHandler>();
            services.AddAuthorizationBuilder()
                .AddPolicy(AdminPolicy.Name, policy => policy
                    .RequireAuthenticatedUser()
                    .AddRequirements(new AdminRequirement()));

            return services;
        }
    }
}
