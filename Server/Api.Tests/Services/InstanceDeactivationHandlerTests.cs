// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Contracts;
using Gaeco.Access.Projection;
using Gaeco.Access.Projection.Testing;
using Gaeco.Guideline.Contracts;
using Gaeco.Guideline.Projection;
using Gaeco.Instance.Api.Services;
using Gaeco.Instance.Api.Utilities.Interfaces;
using Gaeco.Instance.Api.Utilities.Provider;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Graph;
using Gaeco.Instance.Domain.Repositories;
using Gaeco.Instance.Infrastructure;
using Gaeco.Instance.Infrastructure.Repositories;
using Gaeco.Instance.Api.Tests.TestData;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Shouldly;
using Xunit;
using static Gaeco.Instance.Api.Tests.TestData.GuidelineEvents;

namespace Gaeco.Instance.Api.Tests.Services;

/// <summary>
/// A classification no guideline defines any more deactivates its instances instead of deleting them,
/// and a classification defined again reactivates them, decided once the guideline projection is
/// caught up. Driven through the real guideline and access projections on one database, so the hook
/// sees what the consumer would show it and the rights are read the way every API request reads them.
/// </summary>
public sealed class InstanceDeactivationHandlerTests : IAsyncLifetime
{
    private static readonly Guid UseCaseA = Guid.Parse("6f1c0000-0000-0000-0000-00000000000a");
    private static readonly Guid UseCaseB = Guid.Parse("6f1c0000-0000-0000-0000-00000000000b");
    private const string HasPart = "https://example.org/hasPart";

    private static readonly Guid Editors = Guid.Parse("0b7e0000-0000-0000-0000-000000000001");

    private readonly IGraphChangeNotifier _graphChangeNotifier = Substitute.For<IGraphChangeNotifier>();
    private readonly IGraphEventStore _graphEventStore = Substitute.For<IGraphEventStore>();

    // The relations of the graph; the graph store itself is ArcadeDB and not part of these tests.
    private readonly List<ClassifiedRelation> _relations = [];

    // Makes reading the use cases holding a classification fail, as a database timeout would.
    private Exception? _readFails;

    // The use case holding each instance stored.
    private readonly Dictionary<string, Guid> _useCaseOf = [];

    private GuidelineProjectionDatabase _database = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _graphEventStore.WaitingFor(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<PendingRelation>>([]));

        _database = await GuidelineProjectionDatabase.CreateAsync(services =>
        {
            services.AddScoped(InstanceRepository);
            services.AddScoped<IDeactivatedClassificationStore, DeactivatedClassificationStore>();
            services.AddSingleton(_graphChangeNotifier);
            services.AddSingleton(_graphEventStore);
            services.AddGuidelineProjectionHandler<InstanceDeactivationHandler>();

            services.AddAccessProjection<InstanceServiceDbContext>(o =>
            {
                o.ConsumerGroup = "instance-service-tests";
                o.BootstrapServers = "unused:9092";
            });
            services.AddAccessProjector<InstanceServiceDbContext>();
            services.AddScoped<IAccessRightsProvider, AccessRightsProvider>();
        });
    }

    public ValueTask DisposeAsync() => _database.DisposeAsync();

    /// <summary>The graph store, answering the reads the hook makes from the metadata rows and <see cref="_relations"/>.</summary>
    private IInstanceRepository InstanceRepository(IServiceProvider provider)
    {
        var db = provider.GetRequiredService<InstanceServiceDbContext>();
        var repository = Substitute.For<IInstanceRepository>();
        repository.GetMetadata(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<string, InstanceMetaData>>(new Dictionary<string, InstanceMetaData>()));
        repository.GetMetadataOfClassifications(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                var classifications = call.Arg<IReadOnlyCollection<string>>().ToList();
                return (IReadOnlyList<InstanceMetaData>)await db.InstanceMetadata.AsNoTracking()
                    .Where(m => classifications.Contains(m.ClassificationId))
                    .OrderBy(m => m.Id)
                    .ToListAsync();
            });
        repository.UseCasesHolding(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                if (_readFails is not null)
                    throw _readFails;
                var classifications = call.Arg<IReadOnlyCollection<string>>().ToList();
                return (IReadOnlyList<Guid>)await (
                        from member in db.InstanceMemberships.AsNoTracking()
                        join instance in db.InstanceMetadata.AsNoTracking() on member.InstanceId equals instance.Id
                        where classifications.Contains(instance.ClassificationId)
                        select member.UseCaseId)
                    .Distinct()
                    .ToListAsync();
            });
        repository.GetRelations(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var ids = call.Arg<IReadOnlyCollection<string>>().ToHashSet();
                return (IReadOnlyList<ClassifiedRelation>)_relations.Where(r => ids.Contains(r.SubjectId) || ids.Contains(r.ObjectId)).ToList();
            });
        return repository;
    }

    [Fact]
    public async Task A_deleted_classification_keeps_its_instances_marked_and_announces_nothing()
    {
        await _database.ApplyAsync(Upserted(GuidelineA, Wall()), Upserted(GuidelineA, Wall("door")));
        await StoreAsync(Instance("i-1", "wall", UseCaseA), Instance("i-2", "wall", UseCaseA), Instance("i-3", "wall", UseCaseB), Instance("d-1", "door", UseCaseA));

        await _database.ApplyAsync(Deleted(GuidelineA, "wall"));
        await _database.CaughtUpAsync();

        (await MetadataIdsAsync()).ShouldBe(["d-1", "i-1", "i-2", "i-3"]);
        (await DeactivatedAsync()).ShouldBe(["wall"]);
        _graphChangeNotifier.Received(1).NotifyChanged(UseCaseA);
        _graphChangeNotifier.Received(1).NotifyChanged(UseCaseB);
        _graphEventStore.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task Nothing_is_deactivated_before_the_projection_is_caught_up()
    {
        await _database.ApplyAsync(Upserted(GuidelineA, Wall()));
        await StoreAsync(Instance("i-1", "wall", UseCaseA));

        // A batch with the first half of a publication that moves the classification to guideline B.
        await _database.ApplyAsync(Deleted(GuidelineA, "wall"));
        (await DeactivatedAsync()).ShouldBeEmpty();

        await _database.ApplyAsync(Upserted(GuidelineB, Wall()));
        await _database.CaughtUpAsync();

        (await DeactivatedAsync()).ShouldBeEmpty();
        _graphChangeNotifier.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task Instances_stay_active_while_another_guideline_still_defines_their_classification()
    {
        await _database.ApplyAsync(Upserted(GuidelineA, Wall()), Upserted(GuidelineB, Wall()));
        await StoreAsync(Instance("i-1", "wall", UseCaseA));

        await _database.ApplyAsync(Deleted(GuidelineA, "wall"));
        await _database.CaughtUpAsync();
        (await DeactivatedAsync()).ShouldBeEmpty();

        // The last guideline that defined it lets go.
        await _database.ApplyAsync(Deleted(GuidelineB, "wall"));
        await _database.CaughtUpAsync();
        (await DeactivatedAsync()).ShouldBe(["wall"]);
    }

    [Fact]
    public async Task A_classification_that_is_only_referenced_any_more_is_deactivated_like_a_deleted_one()
    {
        await _database.ApplyAsync(Upserted(GuidelineA, Wall()));
        await StoreAsync(Instance("i-1", "wall", UseCaseA));

        await _database.ApplyAsync(Upserted(GuidelineA, Wall() with { ReferencedOnly = true }));
        await _database.CaughtUpAsync();

        (await DeactivatedAsync()).ShouldBe(["wall"]);
    }

    [Fact]
    public async Task Upserts_announce_nothing_while_nothing_is_deactivated()
    {
        await StoreAsync(Instance("i-1", "wall", UseCaseA));

        await _database.ApplyAsync(
            Header(GuidelineA, "IFC 4.3"),
            Upserted(GuidelineA, Wall()),
            Upserted(GuidelineA, Wall() with { Properties = [] }));
        await _database.CaughtUpAsync();

        (await DeactivatedAsync()).ShouldBeEmpty();
        _graphChangeNotifier.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task A_deleted_guideline_deactivates_its_classifications_except_those_defined_elsewhere()
    {
        await _database.ApplyAsync(
            Header(GuidelineA, "IFC 4.3"),
            Upserted(GuidelineA, Wall()),
            Upserted(GuidelineA, Wall("door")),
            Upserted(GuidelineA, Wall("slab")),
            Upserted(GuidelineB, Wall("door")));
        await StoreAsync(Instance("i-1", "wall", UseCaseA), Instance("s-1", "slab", UseCaseA), Instance("d-1", "door", UseCaseA));

        // A deleted guideline is a tombstone for its header and one for each of its classifications.
        await _database.ApplyAsync(
            new GuidelineDeleted { GuidelineId = GuidelineA }, Deleted(GuidelineA, "wall"), Deleted(GuidelineA, "door"), Deleted(GuidelineA, "slab"));
        await _database.CaughtUpAsync();

        (await DeactivatedAsync()).ShouldBe(["slab", "wall"]);
        (await MetadataIdsAsync()).ShouldBe(["d-1", "i-1", "s-1"]);
    }

    [Fact]
    public async Task Catching_up_again_announces_nothing_more()
    {
        await _database.ApplyAsync(Upserted(GuidelineA, Wall()));
        await StoreAsync(Instance("i-1", "wall", UseCaseA));
        await _database.ApplyAsync(Deleted(GuidelineA, "wall"));
        await _database.CaughtUpAsync();
        _graphChangeNotifier.ClearReceivedCalls();

        // The reader reaches the end again, e.g. after a restart, with the same state.
        await _database.CaughtUpAsync();

        (await DeactivatedAsync()).ShouldBe(["wall"]);
        _graphChangeNotifier.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task A_classification_defined_again_clears_the_mark_and_announces_nothing()
    {
        await _database.ApplyAsync(Upserted(GuidelineA, Wall()), Upserted(GuidelineA, Wall("door")), Upserted(GuidelineA, Wall("slab")));
        await StoreAsync(
            Instance("w-1", "wall", UseCaseA, ("height", "3")),
            Instance("w-2", "wall", UseCaseB),
            Instance("d-1", "door", UseCaseA),
            Instance("s-1", "slab", UseCaseA));
        _relations.AddRange(
        [
            new ClassifiedRelation("w-1", "wall", HasPart, "d-1", "door"),
            new ClassifiedRelation("s-1", "slab", HasPart, "w-1", "wall"),
            new ClassifiedRelation("w-1", "wall", HasPart, "w-2", "wall"),
        ]);
        await _database.ApplyAsync(Deleted(GuidelineA, "slab"), Deleted(GuidelineA, "wall"));
        await _database.CaughtUpAsync();
        _graphChangeNotifier.ClearReceivedCalls();

        await _database.ApplyAsync(Upserted(GuidelineA, Wall()));
        await _database.CaughtUpAsync();

        (await DeactivatedAsync()).ShouldBe(["slab"]);
        (await MetadataIdsAsync()).ShouldBe(["d-1", "s-1", "w-1", "w-2"]);
        _graphChangeNotifier.Received(1).NotifyChanged(UseCaseA);
        _graphChangeNotifier.Received(1).NotifyChanged(UseCaseB);
        // Announcing them again is the event router's.
        _graphEventStore.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task A_classification_defined_again_by_another_guideline_reactivates_its_instances()
    {
        await _database.ApplyAsync(Upserted(GuidelineA, Wall()));
        await StoreAsync(Instance("w-1", "wall", UseCaseA));
        await _database.ApplyAsync(Deleted(GuidelineA, "wall"));
        await _database.CaughtUpAsync();

        await _database.ApplyAsync(Upserted(GuidelineB, Wall()));
        await _database.CaughtUpAsync();

        (await DeactivatedAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task Deactivated_instances_are_invisible_through_the_rights_and_visible_again_once_reactivated()
    {
        await _database.ApplyAsync(Upserted(GuidelineA, Wall()), Upserted(GuidelineA, Wall("door")));
        await ApplyRightsAsync(
            Rights("wall", ("height", AccessRights.Write)),
            Rights("door", ("height", AccessRights.Read)));

        // Marked by its rights alone: there are no instances of it.
        await _database.ApplyAsync(Deleted(GuidelineA, "wall"));
        await _database.CaughtUpAsync();

        (await ClassificationsWithRightsAsync()).ShouldBe(["door"]);

        await _database.ApplyAsync(Upserted(GuidelineA, Wall()));
        await _database.CaughtUpAsync();

        (await ClassificationsWithRightsAsync()).ShouldBe(["door", "wall"]);
    }

    [Fact]
    public async Task A_deleted_guideline_that_comes_back_reactivates_its_instances()
    {
        await _database.ApplyAsync(Header(GuidelineA, "IFC 4.3"), Upserted(GuidelineA, Wall()), Upserted(GuidelineA, Wall("door")));
        await StoreAsync(Instance("w-1", "wall", UseCaseA), Instance("d-1", "door", UseCaseA));
        _relations.Add(new ClassifiedRelation("w-1", "wall", HasPart, "d-1", "door"));
        await _database.ApplyAsync(new GuidelineDeleted { GuidelineId = GuidelineA }, Deleted(GuidelineA, "wall"), Deleted(GuidelineA, "door"));
        await _database.CaughtUpAsync();
        (await DeactivatedAsync()).ShouldBe(["door", "wall"]);

        await _database.ApplyAsync(Header(GuidelineA, "IFC 4.3"), Upserted(GuidelineA, Wall()), Upserted(GuidelineA, Wall("door")));
        await _database.CaughtUpAsync();

        (await DeactivatedAsync()).ShouldBeEmpty();
        (await MetadataIdsAsync()).ShouldBe(["d-1", "w-1"]);
    }

    [Fact]
    public async Task A_failed_deactivation_rolls_the_mark_back_so_that_the_next_catch_up_marks_again()
    {
        await _database.ApplyAsync(Upserted(GuidelineA, Wall()));
        await StoreAsync(Instance("w-1", "wall", UseCaseA));
        await _database.ApplyAsync(Deleted(GuidelineA, "wall"));
        _readFails = new TimeoutException();

        await Should.ThrowAsync<TimeoutException>(() => _database.CaughtUpAsync());

        // The mark shares the transaction of the catch-up: the reader restarts and calls again.
        (await DeactivatedAsync()).ShouldBeEmpty();

        _readFails = null;
        await _database.CaughtUpAsync();

        (await DeactivatedAsync()).ShouldBe(["wall"]);
    }
    private InstanceMetaData Instance(string id, string classificationId, Guid useCaseId, params (string Key, string Value)[] properties)
    {
        _useCaseOf[id] = useCaseId;
        return new()
        {
            Id = id,
            Name = id,
            ClassificationId = classificationId,
            Properties = properties.ToDictionary(p => p.Key, p => p.Value),
        };
    }

    private async Task StoreAsync(params InstanceMetaData[] instances)
    {
        await using var scope = _database.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InstanceServiceDbContext>();
        db.InstanceMetadata.AddRange(instances);
        db.InstanceMemberships.AddRange(instances.Select(instance => new InstanceMembership { InstanceId = instance.Id, UseCaseId = _useCaseOf[instance.Id] }));
        await db.SaveChangesAsync(Ct);
    }

    private async Task<List<string>> MetadataIdsAsync()
    {
        await using var scope = _database.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<InstanceServiceDbContext>().InstanceMetadata
            .Select(m => m.Id)
            .OrderBy(id => id)
            .ToListAsync(Ct);
    }

    private async Task<List<string>> DeactivatedAsync()
    {
        await using var scope = _database.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<IDeactivatedClassificationStore>().List(Ct))
            .Select(classification => classification.Identifier)
            .ToList();
    }

    private static ClassificationRightsUpserted Rights(string classification, params (string Property, string Right)[] properties) => new()
    {
        UseCaseId = UseCaseA,
        UserGroupId = Editors,
        ClassificationIdentifier = classification,
        Properties = properties.Select(p => new PropertyRightContent { PropertyIdentifier = p.Property, Right = p.Right }).ToList()
    };

    private async Task ApplyRightsAsync(params ClassificationRightsUpserted[] events)
    {
        foreach (var @event in events)
        {
            await using var scope = _database.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IAccessProjector>().ApplyAsync(@event, Ct);
        }
    }

    /// <summary>The classifications the caller's rights reach in use case A, as a request reads them.</summary>
    private async Task<List<string>> ClassificationsWithRightsAsync()
    {
        await using var scope = _database.CreateScope();
        var provider = scope.ServiceProvider.GetRequiredService<IAccessRightsProvider>();
        var mine = await provider.GetAccessRightsAsync(UseCaseA, [Editors.ToString()], Ct);
        return mine.Select(r => r.ClassificationIdentifier).Distinct().Order().ToList();
    }

}
