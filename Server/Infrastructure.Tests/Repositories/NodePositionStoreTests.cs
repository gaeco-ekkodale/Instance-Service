// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using Gaeco.Instance.Domain.Models.Enums;
using Gaeco.Instance.Domain.Repositories;
using Gaeco.Instance.Infrastructure.Repositories;
using Gaeco.Instance.Infrastructure.Tests.TestUtils.Fixtures;
using Shouldly;

namespace Gaeco.Instance.Infrastructure.Tests.Repositories;

/// <summary>
/// Places on boards against a real Postgres: the last write of a node wins, every write that
/// changed something takes the next sequence of its board, and a reader gets what changed since.
/// </summary>
public class NodePositionStoreTests(PostgresDatabaseFixture database, ITestOutputHelper output) : IClassFixture<PostgresDatabaseFixture>
{
    private const string Board = "hierarchy";
    private readonly Guid _useCase = Guid.NewGuid();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<WrittenPlaces?> WriteAsync(Placement placement, params PlacedNode[] nodes)
    {
        await using var context = database.CreateContext();
        return await new NodePositionStore(context).Write(_useCase, Board, nodes, placement, "user-1", Ct);
    }

    private async Task<BoardPlaces> ReadAsync(long since = 0, string board = Board)
    {
        await using var context = database.CreateContext();
        return await new NodePositionStore(context).Read(_useCase, board, since, Ct);
    }

    private static Dictionary<string, PlacedNode> ById(BoardPlaces read) => read.Nodes.ToDictionary(n => n.NodeId);

    [Fact]
    public async Task A_BoardNeverWritten_HasSequenceZeroAndNoPlaces()
    {
        var read = await ReadAsync();

        read.Sequence.ShouldBe(0);
        read.Nodes.ShouldBeEmpty();
    }

    [Fact]
    public async Task Every_Write_TakesTheNextSequence_AndTheLastWriteOfANodeWins()
    {
        var first = await WriteAsync(Placement.Move, new("a", 1, 1), new("b", 2, 2));
        var second = await WriteAsync(Placement.Move, new("b", 5, 6), new("c", 7, 8));

        (first!.Sequence, second!.Sequence).ShouldBe((1L, 2L));
        var all = await ReadAsync();
        all.Sequence.ShouldBe(2);
        ById(all).ShouldBe(new Dictionary<string, PlacedNode>
        {
            ["a"] = new("a", 1, 1, true),
            ["b"] = new("b", 5, 6, true),
            ["c"] = new("c", 7, 8, true),
        }, ignoreOrder: true);

        // Since the first write: what the second one set, with its latest place.
        var since = await ReadAsync(since: 1);
        since.Sequence.ShouldBe(2);
        since.Nodes.Select(n => n.NodeId).ShouldBe(["b", "c"], ignoreOrder: true);
        (await ReadAsync(since: 2)).Nodes.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_NodeGivenTwiceInOneWrite_TakesTheLastPlace()
    {
        var written = await WriteAsync(Placement.Move, new("a", 1, 1), new("a", 3, 4));

        written!.Nodes.ShouldHaveSingleItem().ShouldBe(new PlacedNode("a", 3, 4, true));
    }

    [Fact]
    public async Task Place_SetsOnlyNodesWithoutAPlace_AndWithNothingNewKeepsTheSequence()
    {
        await WriteAsync(Placement.Move, new PlacedNode("a", 1, 1));

        var placed = await WriteAsync(Placement.Place, new("a", 9, 9), new("b", 2, 2));
        placed!.Sequence.ShouldBe(2);
        placed.Nodes.ShouldHaveSingleItem().ShouldBe(new PlacedNode("b", 2, 2, false));

        (await WriteAsync(Placement.Place, new("a", 9, 9), new("b", 9, 9))).ShouldBeNull();
        var read = await ReadAsync();
        read.Sequence.ShouldBe(2);
        ById(read)["a"].ShouldBe(new PlacedNode("a", 1, 1, true));
        ById(read)["b"].ShouldBe(new PlacedNode("b", 2, 2, false));
    }

    [Fact]
    public async Task Arrange_ReplacesThePlaces_NoneOfThemByHand()
    {
        await WriteAsync(Placement.Move, new PlacedNode("a", 1, 1));

        await WriteAsync(Placement.Arrange, new("a", 5, 5), new("b", 6, 6));

        ById(await ReadAsync()).Values.ShouldBe([new PlacedNode("a", 5, 5, false), new PlacedNode("b", 6, 6, false)], ignoreOrder: true);
    }

    [Fact]
    public async Task Boards_AreApart_AndDeletingTheUseCaseForgetsAll()
    {
        await WriteAsync(Placement.Move, new PlacedNode("a", 1, 1));
        await using (var context = database.CreateContext())
            await new NodePositionStore(context).Write(_useCase, "class", [new("a", 2, 2)], Placement.Move, "user-1", Ct);

        ById(await ReadAsync())["a"].X.ShouldBe(1);
        ById(await ReadAsync(board: "class"))["a"].X.ShouldBe(2);
        (await ReadAsync(board: "class")).Sequence.ShouldBe(1);

        await using (var context = database.CreateContext())
            await new NodePositionStore(context).DeleteUseCase(_useCase, Ct);

        (await ReadAsync()).ShouldBe(new BoardPlaces(0, []), new BoardPlacesComparer());
        (await ReadAsync(board: "class")).Nodes.ShouldBeEmpty();
    }

    [Fact]
    public async Task Concurrent_Writes_TakeOneSequenceEach()
    {
        var sequences = await Task.WhenAll(Enumerable.Range(0, 12).Select(i => WriteAsync(Placement.Move, new PlacedNode("a", i, i))));

        sequences.Select(w => w!.Sequence).Order().ShouldBe(Enumerable.Range(1, 12).Select(i => (long)i));
        var read = await ReadAsync();
        read.Sequence.ShouldBe(12);
        // The write with the highest sequence committed last and wins.
        var last = sequences.MaxBy(w => w!.Sequence)!.Nodes.Single();
        read.Nodes.ShouldHaveSingleItem().X.ShouldBe(last.X);
    }

    /// <summary>
    /// The numbers behind the snapshot format: an Arrange of the 57,590 instances of the IFC use case
    /// written and read back, and the snapshot's size as JSON columns and as binary.
    /// </summary>
    [Fact(Explicit = true)]
    public async Task Measure_AnArrangeOfAnIfcUseCase()
    {
        const int count = 57_590;
        var random = new Random(1);
        var nodes = Enumerable.Range(0, count)
            .Select(_ => new PlacedNode(Guid.NewGuid().ToString(), (float)(random.NextDouble() * 4000 - 2000), (float)(random.NextDouble() * 4000 - 2000)))
            .ToArray();

        await WriteAsync(Placement.Arrange, nodes);
        var write = Stopwatch.StartNew();
        await WriteAsync(Placement.Arrange, nodes);
        write.Stop();
        var place = Stopwatch.StartNew();
        await WriteAsync(Placement.Place, nodes);
        place.Stop();

        await ReadAsync();
        var read = Stopwatch.StartNew();
        var snapshot = await ReadAsync();
        read.Stop();
        snapshot.Nodes.Count.ShouldBe(count);

        var json = JsonSerializer.SerializeToUtf8Bytes(new
        {
            sequence = snapshot.Sequence,
            canWrite = true,
            ids = snapshot.Nodes.Select(n => n.NodeId),
            x = snapshot.Nodes.Select(n => n.X),
            y = snapshot.Nodes.Select(n => n.Y),
            byHand = Array.Empty<int>()
        });
        var serialize = Stopwatch.StartNew();
        json = JsonSerializer.SerializeToUtf8Bytes(new
        {
            sequence = snapshot.Sequence,
            canWrite = true,
            ids = snapshot.Nodes.Select(n => n.NodeId),
            x = snapshot.Nodes.Select(n => n.X),
            y = snapshot.Nodes.Select(n => n.Y),
            byHand = Array.Empty<int>()
        });
        serialize.Stop();
        using var gzipped = new MemoryStream();
        await using (var gzip = new GZipStream(gzipped, CompressionLevel.Fastest, leaveOpen: true))
            await gzip.WriteAsync(json, Ct);
        var binary = count * (16 + 4 + 4);

        output.WriteLine($"Arrange of {count} written in {write.ElapsedMilliseconds} ms, Place of all (none new) in {place.ElapsedMilliseconds} ms");
        output.WriteLine($"Snapshot read in {read.ElapsedMilliseconds} ms, serialized in {serialize.ElapsedMilliseconds} ms");
        output.WriteLine($"Snapshot as JSON columns {json.Length / 1024} KiB, gzipped {gzipped.Length / 1024} KiB; as binary {binary / 1024} KiB");
    }

    private sealed class BoardPlacesComparer : IEqualityComparer<BoardPlaces>
    {
        public bool Equals(BoardPlaces? x, BoardPlaces? y) => x!.Sequence == y!.Sequence && x.Nodes.SequenceEqual(y.Nodes);
        public int GetHashCode(BoardPlaces obj) => obj.Sequence.GetHashCode();
    }
}
