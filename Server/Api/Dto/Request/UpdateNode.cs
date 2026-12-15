// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.Instance.Api.Dto.Request;

/// <summary>
/// Data transfer object for updating a node.
/// </summary>
public class UpdateInstance
{

    /// <summary>
    /// The name of the node, or <c>null</c> to leave it. Written to the name property of the
    /// classification, if it has one.
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// The version of the node the client loaded. A value someone else changed since is a conflict.
    /// </summary>
    public long? Version { get; set; }

    /// <summary>
    /// The values that changed, and only those: a value that did not change but someone else changed
    /// meanwhile would count as a conflict. An empty value clears the property.
    /// </summary>
    /// <remarks>
    /// Key: the id or the name of the property of a guideline.
    /// Value: the value of the property.
    /// </remarks>
    public Dictionary<string, string> Properties { get; set; } = new();

}
