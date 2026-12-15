// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Confluent.Kafka;
using Gaeco.Graph.Contracts;
using Gaeco.Instance.Api.Messaging;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using Xunit;

namespace Gaeco.Instance.Api.Tests.Messaging;

/// <summary>The assigned use cases are the state topics the broker lists, asked only on demand.</summary>
public sealed class AssignedUseCasesTests
{
    private static readonly Guid Assigned = Guid.Parse("6f1c0000-0000-0000-0000-000000000001");
    private static readonly Guid Other = Guid.Parse("6f1c0000-0000-0000-0000-000000000002");

    private readonly FakeClock _clock = new(DateTimeOffset.Parse("2026-11-27T10:00:00Z"));
    private readonly Queue<Func<IReadOnlyList<string>>> _answers = new();
    private int _reads;

    private AssignedUseCases Service() => new(() =>
    {
        _reads++;
        return _answers.Dequeue()();
    }, _clock, NullLogger<AssignedUseCases>.Instance);

    [Fact]
    public async Task OnlyStateTopicsCount_AndAnAnswerIsKeptForAFewSeconds()
    {
        _answers.Enqueue(() => [GraphTopics.Current(Assigned), GraphTopics.Inbox("core-instance"), "ekkodale.gaeco.core-use-case.public.usecases"]);
        _answers.Enqueue(() => [GraphTopics.Current(Assigned), GraphTopics.Current(Other)]);
        var service = Service();

        (await service.GetAsync(TestContext.Current.CancellationToken)).ShouldBe([Assigned]);
        _clock.Now += AssignedUseCases.CacheDuration - TimeSpan.FromSeconds(1);
        (await service.GetAsync(TestContext.Current.CancellationToken)).ShouldBe([Assigned]);
        _reads.ShouldBe(1);

        _clock.Now += TimeSpan.FromSeconds(1);
        (await service.GetAsync(TestContext.Current.CancellationToken)).ShouldBe([Assigned, Other], ignoreOrder: true);
        _reads.ShouldBe(2);
    }

    [Fact]
    public async Task ABrokerThatDoesNotAnswer_KeepsTheLastAnswer_AndFailsWithoutOne()
    {
        _answers.Enqueue(() => throw new KafkaException(ErrorCode.Local_TimedOut));
        _answers.Enqueue(() => [GraphTopics.Current(Assigned)]);
        _answers.Enqueue(() => throw new KafkaException(ErrorCode.Local_TimedOut));
        var service = Service();

        await Should.ThrowAsync<KafkaException>(() => service.GetAsync(TestContext.Current.CancellationToken));
        (await service.GetAsync(TestContext.Current.CancellationToken)).ShouldBe([Assigned]);
        _clock.Now += AssignedUseCases.CacheDuration;
        (await service.GetAsync(TestContext.Current.CancellationToken)).ShouldBe([Assigned]);
        _reads.ShouldBe(3);
    }

    private sealed class FakeClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
