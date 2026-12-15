// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gremlin.Net.Driver.Exceptions;
using Gremlin.Net.Driver.Messages;
using Gaeco.Instance.Infrastructure.Repositories;
using Shouldly;

namespace Gaeco.Instance.Infrastructure.Tests.Repositories;

/// <summary>
/// Graph reads wait for the deletions of this process and the other way round; a read that steps onto
/// a record deleted meanwhile anyway, as ArcadeDB reports it, is read again; other failures are not.
/// </summary>
public class ConcurrentDeletesTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ResponseException Deleted() =>
        new(ResponseStatusCode.ServerError, new Dictionary<string, object>(), "ServerError: Record #1:22647 not found");

    [Fact]
    public async Task When_AReadMeetsARecordDeletedMeanwhile_Then_ItIsReadAgain()
    {
        var attempts = 0;

        var result = await ConcurrentDeletes.Retry(() =>
        {
            attempts++;
            return attempts < 3 ? throw Deleted() : Task.FromResult("graph");
        }, Ct);

        result.ShouldBe("graph");
        attempts.ShouldBe(3);
    }

    [Fact]
    public async Task When_TheRecordKeepsDisappearing_Then_TheLastFailureIsThrown()
    {
        var attempts = 0;

        var act = () => ConcurrentDeletes.Retry<string>(() =>
        {
            attempts++;
            throw Deleted();
        }, Ct);

        await act.ShouldThrowAsync<ResponseException>();
        attempts.ShouldBe(ConcurrentDeletes.Attempts);
    }

    [Fact]
    public async Task When_AReadFailsOtherwise_Then_ItIsNotReadAgain()
    {
        var attempts = 0;

        var act = () => ConcurrentDeletes.Retry<string>(() =>
        {
            attempts++;
            throw new ResponseException(ResponseStatusCode.ServerEvaluationError, new Dictionary<string, object>(), "Syntax error");
        }, Ct);

        await act.ShouldThrowAsync<ResponseException>();
        attempts.ShouldBe(1);
    }

    [Fact]
    public async Task When_ADeletionStartsDuringARead_Then_ItWaitsForTheRead_AndANewReadWaitsForIt()
    {
        var order = new List<string>();
        var readStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var firstRead = ConcurrentDeletes.Read(async () =>
        {
            readStarted.SetResult();
            await finishRead.Task;
            lock (order) order.Add("read 1");
            return 1;
        }, Ct);
        await readStarted.Task;

        var deletion = ConcurrentDeletes.Delete(() =>
        {
            lock (order) order.Add("delete");
            return Task.CompletedTask;
        }, Ct);
        await Task.Delay(100, Ct);
        var secondRead = ConcurrentDeletes.Read(() =>
        {
            lock (order) order.Add("read 2");
            return Task.FromResult(2);
        }, Ct);
        await Task.Delay(100, Ct);

        order.ShouldBeEmpty();
        finishRead.SetResult();
        await Task.WhenAll(firstRead, deletion, secondRead);

        order.ShouldBe(["read 1", "delete", "read 2"]);
    }
}
