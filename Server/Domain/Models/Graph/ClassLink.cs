// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.Instance.Domain.Models.Graph;

/// <summary>
/// How many relations of one predicate lead from the instances of one classification to those of
/// another: one line of the overview of a graph.
/// </summary>
/// <param name="SubjectClassificationId">The classification of the subjects.</param>
/// <param name="PredicateUri">The URI of the predicate.</param>
/// <param name="ObjectClassificationId">The classification of the objects.</param>
/// <param name="Count">The number of relations.</param>
public sealed record ClassLink(string SubjectClassificationId, string PredicateUri, string ObjectClassificationId, int Count);
