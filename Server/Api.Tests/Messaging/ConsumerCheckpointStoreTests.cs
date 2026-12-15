// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Instance.Api.Tests.TestData;
using Gaeco.Instance.Domain.Models.Messaging;
using Gaeco.Instance.Domain.Repositories;
using Gaeco.Instance.Infrastructure;
using Gaeco.Instance.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Shouldly;

namespace Gaeco.Instance.Api.Tests.Messaging;

/// <summary>
/// The read positions of the state topic reader move only from where the reader saw them, so a second
/// reader on the database fails instead of moving them.
/// </summary>
public sealed class ConsumerCheckpointStoreTests : IAsyncLifetime
{
    private const string Topic = "ekkodale.gaeco.graph.public.6f1c0000-0000-0000-0000-000000000001.current";
    private const string Group = "core-instance.graph-current";

    private string _connectionString = string.Empty;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _connectionString = await TestPostgres.CreateDatabaseAsync();

    public async ValueTask DisposeAsync() => await TestPostgres.DropDatabaseAsync(_connectionString);

    private InstanceServiceDbContext Database() =>
        new(new DbContextOptionsBuilder<InstanceServiceDbContext>().UseNpgsql(_connectionString).Options);

    private async Task<T> WithStore<T>(Func<ConsumerCheckpointStore, Task<T>> use)
    {
        await using var db = Database();
        return await use(new ConsumerCheckpointStore(db));
    }

    private Task WithStore(Func<ConsumerCheckpointStore, Task> use) => WithStore(async store =>
    {
        await use(store);
        return true;
    });

    [Fact]
    public async Task A_rebuild_starts_a_position_and_the_reader_moves_it_and_ends_the_rebuild()
    {
        await WithStore(store => store.StartRebuild(Topic, "id-1", 3, 2, seen: null, Group, Ct));
        await WithStore(store => store.Move(Topic, from: 3, generation: 2, rebuilding: true, next: 10, endRebuild: false, Group, Ct));
        await WithStore(store => store.Move(Topic, from: 10, generation: 2, rebuilding: true, next: 12, endRebuild: true, Group, Ct));

        var stored = (await WithStore(store => store.Load(Topic, Ct)))!;
        (stored.Topic, stored.Partition, stored.NextOffset, stored.TopicId, stored.Generation, stored.Rebuilding, stored.ConsumerGroup)
            .ShouldBe((Topic, 0, 12L, "id-1", 2L, false, Group));
        (await WithStore(store => store.LoadAll(Ct))).ShouldHaveSingleItem().Topic.ShouldBe(Topic);
    }

    [Fact]
    public async Task A_second_reader_cannot_start_move_or_delete_a_position_another_one_moved()
    {
        await WithStore(store => store.StartRebuild(Topic, "id-1", 0, 1, seen: null, Group, Ct));
        var seen = (await WithStore(store => store.Load(Topic, Ct)))!;
        await WithStore(store => store.Move(Topic, from: 0, generation: 1, rebuilding: true, next: 5, endRebuild: true, Group, Ct));

        // Each as the second reader would, with the position it saw before the first one moved it.
        await Should.ThrowAsync<CheckpointConflictException>(() => WithStore(store => store.StartRebuild(Topic, "id-1", 0, 1, seen: null, Group, Ct)));
        await Should.ThrowAsync<CheckpointConflictException>(() => WithStore(store => store.StartRebuild(Topic, "id-2", 0, 2, seen, Group, Ct)));
        await Should.ThrowAsync<CheckpointConflictException>(() => WithStore(store => store.Move(Topic, from: 0, generation: 1, rebuilding: true, next: 3, endRebuild: false, Group, Ct)));
        // The rebuild mark counts as well.
        await Should.ThrowAsync<CheckpointConflictException>(() => WithStore(store => store.Move(Topic, from: 5, generation: 1, rebuilding: true, next: 6, endRebuild: false, Group, Ct)));
        await Should.ThrowAsync<CheckpointConflictException>(() => WithStore(store => store.Delete(Topic, from: 0, generation: 1, Ct)));

        var stored = (await WithStore(store => store.Load(Topic, Ct)))!;
        (stored.NextOffset, stored.Generation, stored.Rebuilding, stored.TopicId).ShouldBe((5L, 1L, false, "id-1"));

        await WithStore(store => store.Delete(Topic, from: 5, generation: 1, Ct));
        (await WithStore(store => store.Load(Topic, Ct))).ShouldBeNull();
    }

    [Fact]
    public async Task The_position_is_kept_per_topic_and_partition_whatever_the_consumer_group()
    {
        await WithStore(store => store.StartRebuild(Topic, null, 0, 1, seen: null, "old-group", Ct));
        var seen = (await WithStore(store => store.Load(Topic, Ct)))!;

        // Another group continues the same position: the group is information only.
        await WithStore(store => store.StartRebuild(Topic, null, 0, 2, seen, Group, Ct));

        var stored = (await WithStore(store => store.Load(Topic, Ct)))!;
        (stored.Generation, stored.ConsumerGroup, stored.TopicId).ShouldBe((2L, Group, (string?)null));
    }
}
