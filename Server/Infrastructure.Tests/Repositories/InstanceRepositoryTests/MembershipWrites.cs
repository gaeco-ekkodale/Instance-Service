// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gremlin.Net.Process.Traversal;
using Gaeco.Instance.Infrastructure.Options;
using Gaeco.Instance.Infrastructure.Repositories;
using Gaeco.Instance.Infrastructure.Tests.TestUtils.Fixtures;
using Microsoft.EntityFrameworkCore;
using Shouldly;

namespace Gaeco.Instance.Infrastructure.Tests.Repositories.InstanceRepositoryTests;

/// <summary>
/// Memberships let go of on PostgreSQL, which has statements of its own for them. Only memberships
/// are staged, so the graph is not written.
/// </summary>
[Trait("Category", "Integration")]
public class MembershipWrites(PostgresDatabaseFixture database) : IClassFixture<PostgresDatabaseFixture>
{
    private const string Predicate = "https://gaeco.ekkodale.com/ontology/containsElement";

    private readonly Guid _useCase = Guid.NewGuid();
    private readonly Guid _otherUseCase = Guid.NewGuid();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task FlushAsync(Action<GremlinInstanceRepository> stage)
    {
        await using var context = database.CreateContext();
        var repository = new GremlinInstanceRepository(
            new GraphTraversalSource(), context, new ArcadeDbHttp(new HttpClient(), new GremlinOptions()));
        stage(repository);
        await repository.FlushStaged(Ct);
    }

    [Fact]
    public async Task LettingGo_RemovesExactlyThoseMemberships_OfThatUseCase()
    {
        string[] nodes = ["a", "b", "c"];
        (string Subject, string Object)[] relations = [("a", "b"), ("b", "c"), ("a", "c")];
        await FlushAsync(repository =>
        {
            foreach (var useCase in new[] { _useCase, _otherUseCase })
            {
                foreach (var node in nodes)
                    repository.StageMembership(useCase, node, holds: true);
                foreach (var (subject, @object) in relations)
                    repository.StageRelationMembership(useCase, subject, Predicate, @object, holds: true);
            }
        });

        // a→c pairs a subject and an object let go of in other relations, and stays.
        await FlushAsync(repository =>
        {
            repository.StageMembership(_useCase, "a", holds: false);
            repository.StageMembership(_useCase, "b", holds: false);
            repository.StageRelationMembership(_useCase, "a", Predicate, "b", holds: false);
            repository.StageRelationMembership(_useCase, "b", Predicate, "c", holds: false);
        });

        await using var context = database.CreateContext();
        (await context.InstanceMemberships.Where(m => m.UseCaseId == _useCase).Select(m => m.InstanceId).ToListAsync(Ct))
            .ShouldBe(["c"]);
        (await context.RelationMemberships.Where(m => m.UseCaseId == _useCase).Select(m => new { m.SubjectId, m.ObjectId }).ToListAsync(Ct))
            .ShouldBe([new { SubjectId = "a", ObjectId = "c" }]);
        (await context.InstanceMemberships.CountAsync(m => m.UseCaseId == _otherUseCase, Ct)).ShouldBe(nodes.Length);
        (await context.RelationMemberships.CountAsync(m => m.UseCaseId == _otherUseCase, Ct)).ShouldBe(relations.Length);
    }
}
