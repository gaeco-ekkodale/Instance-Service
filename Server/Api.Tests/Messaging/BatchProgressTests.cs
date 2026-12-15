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

/// <summary>
/// Where the read position goes after a batch that touched more than one partition.
/// </summary>
public class BatchProgressTests
{
    private const string Topic = "topic";

    // Read interleaved: partition 0 at 10 and 11, partition 1 at 5 and 6.
    private static readonly ConsumedMessage[] Batch =
    [
        Message(0, 10), Message(1, 5), Message(0, 11), Message(1, 6),
    ];

    [Fact]
    public void When_TheWholeBatchIsDone_Then_EveryPartitionMovesPastItsLastMessage()
    {
        BatchProgress.Checkpoints(Batch, Batch.Length)
            .ShouldBe([(Topic, 0, 12L), (Topic, 1, 7L)], ignoreOrder: true);
    }

    [Fact]
    public void When_OnlyTheStartIsDone_Then_OnlyItsPartitionsMove()
    {
        BatchProgress.Checkpoints(Batch, 3)
            .ShouldBe([(Topic, 0, 12L), (Topic, 1, 6L)], ignoreOrder: true);
    }

    [Fact]
    public void When_NothingIsDone_Then_NothingMoves()
    {
        BatchProgress.Checkpoints(Batch, 0).ShouldBeEmpty();
    }

    private static ConsumedMessage Message(int partition, long offset) =>
        new(Topic, partition, offset, "{}"u8.ToArray(), new Dictionary<string, string>());
}
