// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Domain.Models.Enums;

namespace Gaeco.Instance.Domain.Models;

/// <summary>
/// The right of one user group on one property of a classification within a use case, as the
/// access projection (<c>Gaeco.Access.Projection</c>) holds it.
/// </summary>
public class AccessRight
{
    /// <summary>
    /// The UseCaseService id of the use case.
    /// </summary>
    public Guid UseCaseId { get; set; }

    /// <summary>
    /// The Keycloak id of the user group.
    /// </summary>
    public Guid UserGroupId { get; set; }

    /// <summary>
    /// The identifier of the classification, as in the guidelines.
    /// </summary>
    public string ClassificationIdentifier { get; set; } = string.Empty;

    /// <summary>
    /// The identifier of the property, the key its values are stored under.
    /// </summary>
    public string PropertyIdentifier { get; set; } = string.Empty;

    /// <summary>
    /// <see cref="PropertyRight.Read"/> or <see cref="PropertyRight.Write"/>; a property without a
    /// right has no entry.
    /// </summary>
    public PropertyRight Right { get; set; }
}
