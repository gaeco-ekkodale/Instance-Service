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

/// <summary>The state topic reader's progress reports each change once it is the current state.</summary>
public class GraphChangesProgressTests
{
    private static readonly Guid Uc1 = Guid.Parse("6f1c0000-0000-0000-0000-0000000000c1");

    [Fact]
    public void EveryChangeOfTheState_RaisesChanged_AfterIt()
    {
        var progress = new GraphChangesProgress();
        var seen = new List<GraphChangesState>();
        progress.Changed += (_, _) => seen.Add(progress.Current);

        progress.Set(Uc1, 0, 5, rebuilding: false, caughtUp: false);
        progress.SetListed();
        progress.Set(Uc1, 5, null, rebuilding: false, caughtUp: true);
        progress.SetError("broker gone");
        progress.SetError(null);
        progress.Remove(Uc1);
        progress.Set(Uc1, 5, 0, rebuilding: false, caughtUp: true);
        progress.Restart();

        seen.Count.ShouldBe(8);
        seen[0].Pending.ShouldBe(5);
        seen[1].Listed.ShouldBeTrue();
        seen[2].CaughtUp.ShouldBeTrue();
        seen[3].LastError.ShouldBe("broker gone");
        seen[4].LastError.ShouldBeNull();
        seen[5].UseCases.ShouldBeEmpty();
        seen[6].UseCases.ShouldContainKey(Uc1);
        seen[7].UseCases.ShouldBeEmpty();
        seen[7].Listed.ShouldBeFalse();
    }

    [Fact]
    public void TheSameState_RaisesNoChanged()
    {
        var progress = new GraphChangesProgress();
        progress.Set(Uc1, 5, 2, rebuilding: false, caughtUp: false);
        progress.SetListed();
        progress.SetError("broker gone");
        var changes = 0;
        progress.Changed += (_, _) => changes++;

        progress.Set(Uc1, 5, 2, rebuilding: false, caughtUp: false);
        // A null pending keeps the last one.
        progress.Set(Uc1, 5, null, rebuilding: false, caughtUp: false);
        progress.SetListed();
        progress.SetError("broker gone");
        progress.Remove(Guid.NewGuid());
        progress.Restart();
        progress.Restart();

        // Only the first restart forgets anything.
        changes.ShouldBe(1);
    }
}
