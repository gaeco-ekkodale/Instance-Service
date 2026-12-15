// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.ComponentModel.DataAnnotations;

namespace Gaeco.Instance.Infrastructure.Options;

/// <summary>
/// Provides a class to manage connection information for keycloak.
/// </summary>
public class KeycloakOptions
{
    public const string Keycloak = "Keycloak";

    /// <summary>The variable with the service's Keycloak client id, set by the AppOrchestrator per container.</summary>
    public const string ClientIdKey = "KEYCLOAK_CLIENT_ID";

    /// <summary>The variable with the secret of the client in <see cref="ClientIdKey"/>.</summary>
    public const string ClientSecretKey = "KEYCLOAK_CLIENT_SECRET";

    /// <summary>
    /// Keycloak server url.
    /// </summary>
    [Required]
    public string? ServerUrl { get; set; }

    /// <summary>
    /// Realm used in the connection.
    /// </summary>
    [Required]
    public string? Realm { get; set; }

    /// <summary>
    /// The service's client (<see cref="ClientIdKey"/>), whose roles decide on admin rights: the
    /// access token lists them under <c>resource_access.&lt;ClientId&gt;.roles</c>, where the client
    /// reads them as well.
    /// </summary>
    [Required(ErrorMessage = $"{ClientIdKey} is not set: the service's Keycloak client, which the AppOrchestrator sets.")]
    public string? ClientId { get; set; }

    /// <summary>
    /// The audience an access token must name in its <c>aud</c> claim (<c>Keycloak:Audience</c>): the service's own
    /// client. Empty: <see cref="ClientId"/>.
    /// </summary>
    public string? Audience
    {
        get => string.IsNullOrEmpty(_audience) ? ClientId : _audience;
        set => _audience = value;
    }

    private string? _audience;

    /// <summary>
    /// The client role of <see cref="ClientId"/> that makes a user an admin.
    /// </summary>
    [Required]
    public string? AdminRole { get; set; }

    /// <summary>
    /// Url to the realm.
    /// </summary>
    [Required]
    public string RealmUrl => $"{ServerUrl}/realms/{Realm}";
}