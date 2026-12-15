// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Api.Dto.Ontology;
using Gaeco.Instance.Api.Utilities.Provider;
using System.Web;

namespace Gaeco.Instance.Api.Services;

/// <summary>
/// Reads the relations the ontology defines for a class.
/// </summary>
public interface IOntologyRelationService
{
    /// <summary>
    /// Gets the relations an instance of the class can take part in, as subject or object, see
    /// <see cref="IOntologyProvider.GetRelationsForClassAsync"/>.
    /// </summary>
    /// <param name="objectUri">The URI of the class, URL encoded or not.</param>
    /// <param name="ct">Cancels the read, e.g. when the caller is gone.</param>
    /// <exception cref="InvalidDataException">The URI is blank once decoded.</exception>
    Task<List<RelationDTO>> GetRelationsAsync(string objectUri, CancellationToken ct = default);
}

/// <inheritdoc/>
public class OntologyRelationService(IOntologyProvider ontologyProvider) : IOntologyRelationService
{
    /// <inheritdoc/>
    public async Task<List<RelationDTO>> GetRelationsAsync(string objectUri, CancellationToken ct = default)
    {
        string decodedObjectUri = HttpUtility.UrlDecode(objectUri);

        if (string.IsNullOrWhiteSpace(decodedObjectUri))
        {
            throw new InvalidDataException("The provided Uri is invalid");
        }

        var relations = await ontologyProvider.GetRelationsForClassAsync(decodedObjectUri, ct);

        return relations.Select(r => new RelationDTO
        {
            SubjectId = r.DomainUri,
            PredicateId = r.PropertyUri,
            Label = r.Label,
            ObjectId = r.RangeUri
        }).ToList();
    }
}
