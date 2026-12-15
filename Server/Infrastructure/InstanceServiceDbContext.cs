// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Projection;
using Gaeco.Guideline.Projection;
using Gaeco.Ontology.Projection;
using Gaeco.UseCase.Projection;
using Gaeco.Instance.Domain.Models;
using Gaeco.Instance.Domain.Models.Graph;
using Gaeco.Instance.Domain.Models.Messaging;
using Gaeco.Instance.Domain.Models.Navigation;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json;

namespace Gaeco.Instance.Infrastructure;

public class InstanceServiceDbContext : DbContext
{
    public InstanceServiceDbContext(DbContextOptions<InstanceServiceDbContext> options) : base(options)
    {
    }

    public DbSet<InstanceMetaData> InstanceMetadata { get; set; }

    public DbSet<InstanceMembership> InstanceMemberships { get; set; }

    public DbSet<RelationMembership> RelationMemberships { get; set; }

    public DbSet<PendingRelation> PendingRelations { get; set; }

    public DbSet<ConsumerCheckpoint> ConsumerCheckpoints { get; set; }

    public DbSet<OutboxMessage> OutboxMessages { get; set; }

    public DbSet<DeactivatedClassification> DeactivatedClassifications { get; set; }

    public DbSet<DeletedUseCase> DeletedUseCases { get; set; }

    public DbSet<NodePosition> NodePositions { get; set; }

    public DbSet<PositionBoard> PositionBoards { get; set; }

    public DbSet<InstanceLock> InstanceLocks { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<InstanceMetaData>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Properties).HasConversion(
                v => JsonConvert.SerializeObject(v),
                v => JsonConvert.DeserializeObject<Dictionary<string, string>>(v) ?? new Dictionary<string, string>()
            ).HasColumnType("jsonb");
            entity.Property(e => e.Sources).HasConversion(
                v => JsonConvert.SerializeObject(v),
                v => JsonConvert.DeserializeObject<Dictionary<string, string>>(v) ?? new Dictionary<string, string>()
            ).HasColumnType("jsonb");

            // Finds the instances of a classification that leaves the guidelines.
            entity.HasIndex(e => e.ClassificationId);

            entity.Property(e => e.Status).HasMaxLength(16);
            entity.Ignore(e => e.IsArchived);
        });

        // Written by GremlinInstanceRepository with SQL of its own, which names the table and the columns.
        modelBuilder.Entity<InstanceMembership>(entity =>
        {
            entity.ToTable("instance_membership");
            entity.HasKey(e => new { e.InstanceId, e.UseCaseId });
            entity.Property(e => e.InstanceId).HasColumnName("instance_id");
            entity.Property(e => e.UseCaseId).HasColumnName("use_case_id");
            entity.Property(e => e.Generation).HasColumnName("generation");

            // The nodes of a use case, for its reads and its deletion.
            entity.HasIndex(e => new { e.UseCaseId, e.InstanceId });
        });

        // Written by GremlinInstanceRepository with SQL of its own, which names the table and the columns.
        modelBuilder.Entity<RelationMembership>(entity =>
        {
            entity.ToTable("relation_membership");
            entity.HasKey(e => new { e.SubjectId, e.PredicateUri, e.ObjectId, e.UseCaseId });
            entity.Property(e => e.UseCaseId).HasColumnName("use_case_id");
            entity.Property(e => e.SubjectId).HasColumnName("subject_id");
            entity.Property(e => e.PredicateUri).HasColumnName("predicate_uri");
            entity.Property(e => e.ObjectId).HasColumnName("object_id");
            entity.Property(e => e.Generation).HasColumnName("generation");

            // The relations at a node; those leaving it are found by the key.
            entity.HasIndex(e => e.ObjectId);

            // The relations of a use case, for its overview and its deletion.
            entity.HasIndex(e => e.UseCaseId);
        });

        // Read by GraphOutboxStore with SQL of its own, which names the table and the columns.
        modelBuilder.Entity<OutboxMessage>(entity =>
        {
            entity.ToTable("outbox_message");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.BatchId).HasColumnName("batch_id");
            entity.Property(e => e.Events).HasColumnName("events").HasConversion(
                v => JsonConvert.SerializeObject(v),
                v => JsonConvert.DeserializeObject<List<OutboxEvent>>(v) ?? new List<OutboxEvent>()
            ).HasColumnType("jsonb");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
        });

        // Written by ConsumerCheckpointStore with SQL of its own, which names the table and the columns.
        modelBuilder.Entity<ConsumerCheckpoint>(entity =>
        {
            entity.ToTable("consumer_checkpoint");
            entity.HasKey(e => new { e.Topic, e.Partition });
            entity.Property(e => e.Topic).HasColumnName("topic").UseCollation("C");
            entity.Property(e => e.Partition).HasColumnName("partition");
            entity.Property(e => e.NextOffset).HasColumnName("next_offset");
            entity.Property(e => e.TopicId).HasColumnName("topic_id");
            entity.Property(e => e.Generation).HasColumnName("generation");
            entity.Property(e => e.Rebuilding).HasColumnName("rebuilding");
            entity.Property(e => e.ConsumerGroup).HasColumnName("consumer_group");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
        });

        modelBuilder.Entity<PendingRelation>(entity =>
        {
            entity.ToTable("pending_relation");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedNever();

            // The triple is the relation's identity: the same edge claimed twice while its object
            // is still missing parks once.
            entity.HasIndex(e => new { e.SubjectId, e.PropertyUri, e.ObjectId }).IsUnique();

            // Every node upsert asks "is anything waiting for this node?", which is this lookup.
            entity.HasIndex(e => e.ObjectId);
        });

        modelBuilder.Entity<DeactivatedClassification>(entity =>
        {
            entity.ToTable("deactivated_classification");
            entity.HasKey(e => e.Identifier);
            // Compared with the classification identifiers of the projections, which are in "C" as well.
            entity.Property(e => e.Identifier).HasColumnName("identifier").UseCollation("C");
            entity.Property(e => e.Since).HasColumnName("since");
        });

        modelBuilder.Entity<DeletedUseCase>(entity =>
        {
            entity.ToTable("deleted_use_case");
            entity.HasKey(e => e.UseCaseId);
            entity.Property(e => e.UseCaseId).HasColumnName("use_case_id").ValueGeneratedNever();
            entity.Property(e => e.Since).HasColumnName("since");
            entity.Property(e => e.CleanedAt).HasColumnName("cleaned_at");
        });

        // Written by NodePositionStore with SQL of its own, which names the columns.
        modelBuilder.Entity<PositionBoard>(entity =>
        {
            entity.ToTable("position_board");
            entity.HasKey(e => new { e.UseCaseId, e.Board });
            entity.Property(e => e.UseCaseId).HasColumnName("use_case_id");
            entity.Property(e => e.Board).HasColumnName("board");
            entity.Property(e => e.Sequence).HasColumnName("sequence");
        });

        modelBuilder.Entity<NodePosition>(entity =>
        {
            entity.ToTable("node_position");
            entity.HasKey(e => new { e.UseCaseId, e.Board, e.NodeId });
            entity.Property(e => e.UseCaseId).HasColumnName("use_case_id");
            entity.Property(e => e.Board).HasColumnName("board");
            entity.Property(e => e.NodeId).HasColumnName("node_id");
            entity.Property(e => e.X).HasColumnName("x");
            entity.Property(e => e.Y).HasColumnName("y");
            entity.Property(e => e.ByHand).HasColumnName("by_hand");
            entity.Property(e => e.Sequence).HasColumnName("sequence");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            entity.Property(e => e.UpdatedBy).HasColumnName("updated_by");

            // What changed on a board since the sequence a client holds.
            entity.HasIndex(e => new { e.UseCaseId, e.Board, e.Sequence });
        });

        modelBuilder.Entity<InstanceLock>(entity =>
        {
            entity.ToTable("instance_lock");
            entity.HasKey(e => e.InstanceId);
            entity.Property(e => e.InstanceId).HasColumnName("instance_id");
            entity.Property(e => e.UseCaseId).HasColumnName("use_case_id");
            entity.Property(e => e.UserId).HasColumnName("user_id");
            entity.Property(e => e.UserName).HasColumnName("user_name");
            entity.Property(e => e.LockedAt).HasColumnName("locked_at");
            entity.Property(e => e.ExpiresAt).HasColumnName("expires_at");
        });

        // Access, guideline, ontology and use case projection tables, written by the packages' consumers
        // only. The prefix names the tables (access_*, guideline_*, ontology_*, usecase_*). Passed by
        // name: the optional schema is a string parameter as well.
        modelBuilder.ApplyAccessProjection(tablePrefix: "access_");
        modelBuilder.ApplyGuidelineProjection(tablePrefix: "guideline_");
        modelBuilder.ApplyOntologyProjection(tablePrefix: "ontology_");
        modelBuilder.ApplyUseCaseProjection(tablePrefix: "usecase_");
    }
}
