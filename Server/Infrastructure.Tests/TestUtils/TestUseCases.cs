// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.Instance.Infrastructure.Tests.TestUtils;

/// <summary>Use case ids the repository tests hold instances and relations in.</summary>
internal static class TestUseCases
{
    public static readonly Guid A = Guid.Parse("0e5ac0de-0000-4000-8000-00000000000a");
    public static readonly Guid B = Guid.Parse("0e5ac0de-0000-4000-8000-00000000000b");
    public static readonly Guid Other = Guid.Parse("0e5ac0de-0000-4000-8000-0000000000ff");
}
