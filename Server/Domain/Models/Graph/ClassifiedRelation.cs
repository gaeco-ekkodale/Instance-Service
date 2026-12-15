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

/// <summary>A relation with the classifications of both its ends.</summary>
/// <param name="SubjectId">The instance the relation starts at.</param>
/// <param name="SubjectClassificationId">Its classification.</param>
/// <param name="PredicateUri">The ontology property URI of the relation.</param>
/// <param name="ObjectId">The instance the relation points at.</param>
/// <param name="ObjectClassificationId">Its classification.</param>
public sealed record ClassifiedRelation(
    string SubjectId, string SubjectClassificationId, string PredicateUri, string ObjectId, string ObjectClassificationId);
