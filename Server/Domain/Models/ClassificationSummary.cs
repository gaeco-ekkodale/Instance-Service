// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.Instance.Domain.Models;

/// <summary>
/// A classification as the classification picker and the graph list it: identifier, display name
/// and the name of its guideline, which tells same-named classifications apart.
/// </summary>
/// <param name="Id">The classification identifier, the ID instances store.</param>
/// <param name="Name">The display name; empty when the guideline has none.</param>
/// <param name="GuidelineName">The display name of the guideline that defines it.</param>
public record ClassificationSummary(string Id, string Name, string GuidelineName);
