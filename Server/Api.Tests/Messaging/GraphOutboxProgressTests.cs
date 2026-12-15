// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Api.Messaging;
using Shouldly;

namespace Gaeco.Instance.Api.Tests.Messaging;

/// <summary>The outbox worker's progress reports each change once it is the current state.</summary>
public class GraphOutboxProgressTests
{
    [Fact]
    public void EveryChangeOfTheState_RaisesChanged_AfterIt()
    {
        var progress = new GraphOutboxProgress();
        var seen = new List<GraphOutboxState>();
        progress.Changed += (_, _) => seen.Add(progress.Current);

        progress.Counted(2);
        progress.Failed();
        progress.Published(1);
        progress.Published(1);
        // Empty already: no change.
        progress.Empty();
        progress.Counted(3);

        seen.ShouldBe(
        [
            new GraphOutboxState { Pending = 2 },
            new GraphOutboxState { Pending = 2, Retrying = true },
            new GraphOutboxState { Pending = 1, Sent = 1 },
            new GraphOutboxState { Pending = 0, Sent = 2 },
            new GraphOutboxState { Pending = 3, Sent = 0 },
        ]);
    }

    [Fact]
    public void TheSameState_RaisesNoChanged()
    {
        var progress = new GraphOutboxProgress();
        var changes = 0;
        progress.Changed += (_, _) => changes++;

        progress.Empty();
        progress.Counted(0);
        progress.Failed();
        progress.Failed();

        changes.ShouldBe(1);
    }
}
