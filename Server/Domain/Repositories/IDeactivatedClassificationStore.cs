// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Domain.Models;

namespace Gaeco.Instance.Domain.Repositories;

/// <summary>
/// The classifications whose instances are deactivated because no guideline defines them any more.
/// </summary>
/// <remarks>
/// Written through the scope's DbContext, so in the transaction of the guideline projection's
/// catch-up hook the marks commit and roll back with it. The marks compare the guideline projection
/// across keys, so they are set and removed only once it is caught up.
/// </remarks>
public interface IDeactivatedClassificationStore
{
    /// <summary>
    /// Marks every classification that instances or access rights name and no guideline defines; one
    /// already marked keeps its date.
    /// </summary>
    /// <param name="ct">Cancels the write.</param>
    /// <returns>The classifications marked by this call, ordered by identifier.</returns>
    Task<IReadOnlyList<string>> DeactivateUndefined(CancellationToken ct = default);

    /// <summary>Removes the marks of the classifications a guideline defines.</summary>
    /// <param name="ct">Cancels the write.</param>
    /// <returns>The classifications no longer marked, ordered by identifier.</returns>
    Task<IReadOnlyList<string>> ReactivateDefined(CancellationToken ct = default);

    /// <summary>Which of the given classifications are deactivated.</summary>
    /// <param name="identifiers">The classification identifiers.</param>
    /// <param name="ct">Cancels the read.</param>
    Task<IReadOnlySet<string>> Deactivated(IReadOnlyCollection<string> identifiers, CancellationToken ct = default);

    /// <summary>Every deactivated classification, ordered by identifier.</summary>
    /// <param name="ct">Cancels the read.</param>
    Task<IReadOnlyList<DeactivatedClassification>> List(CancellationToken ct = default);
}
