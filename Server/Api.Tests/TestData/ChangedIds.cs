// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using NSubstitute;

namespace Gaeco.Instance.Api.Tests.TestData;

/// <summary>Matches the node IDs a change is announced with.</summary>
public static class ChangedIds
{
    /// <summary>Matches a collection of exactly these IDs, in any order.</summary>
    /// <param name="ids">The IDs.</param>
    public static IReadOnlyCollection<string> Are(params string[] ids) =>
        Arg.Is<IReadOnlyCollection<string>>(actual => actual.Order().SequenceEqual(ids.Order()));
}
