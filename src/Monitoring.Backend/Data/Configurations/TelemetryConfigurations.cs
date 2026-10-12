using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Monitoring.Backend.Data.Entities;

namespace Monitoring.Backend.Data.Configurations;

public class MetricSeriesConfiguration : IEntityTypeConfiguration<MetricSeriesEntity>
{
    public void Configure(EntityTypeBuilder<MetricSeriesEntity> builder)
    {
        builder.ToTable("metric_series", "telemetry");
        builder.HasKey(s => s.Id).HasName("pk_metric_series");
        builder.Property(s => s.Id).HasColumnName("id").UseIdentityAlwaysColumn();
        builder.Property(s => s.HostId).HasColumnName("host_id");
        builder.Property(s => s.MetricKindId).HasColumnName("metric_kind_id");
        builder.Property(s => s.Instance).HasColumnName("instance");
        builder.Property(s => s.LastKnotTs).HasColumnName("last_knot_ts");
        builder.Property(s => s.LastKnotValue).HasColumnName("last_knot_value");
        builder.Property(s => s.CreatedAt).HasColumnName("created_at");

        builder.HasIndex(s => new { s.HostId, s.MetricKindId, s.Instance }).IsUnique()
            .HasDatabaseName("uq_metric_series_host_kind_instance");
        builder.HasIndex(s => s.MetricKindId).HasDatabaseName("ix_metric_series_metric_kind_id");
        builder.HasOne<HostEntity>().WithMany().HasForeignKey(s => s.HostId)
            .HasConstraintName("fk_metric_series_host").OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<MetricKindEntity>().WithMany().HasForeignKey(s => s.MetricKindId)
            .HasConstraintName("fk_metric_series_metric_kind").OnDelete(DeleteBehavior.Restrict);
    }
}

public class IngestBatchConfiguration : IEntityTypeConfiguration<IngestBatchEntity>
{
    public void Configure(EntityTypeBuilder<IngestBatchEntity> builder)
    {
        builder.ToTable("ingest_batch", "telemetry", t => t.HasCheckConstraint(
            "ck_ingest_batch_payload_bytes", "payload_bytes >= 0"));
        builder.HasKey(b => b.Id).HasName("pk_ingest_batch");
        builder.Property(b => b.Id).HasColumnName("id").UseIdentityAlwaysColumn();
        builder.Property(b => b.HostId).HasColumnName("host_id");
        builder.Property(b => b.BatchUid).HasColumnName("batch_uid");
        builder.Property(b => b.ProtocolVersion).HasColumnName("protocol_version");
        builder.Property(b => b.AlgorithmId).HasColumnName("algorithm_id");
        builder.Property(b => b.PayloadBytes).HasColumnName("payload_bytes");
        builder.Property(b => b.FirstTs).HasColumnName("first_ts");
        builder.Property(b => b.LastTs).HasColumnName("last_ts");
        builder.Property(b => b.ReceivedAt).HasColumnName("received_at");

        // The idempotency key: INSERT ... ON CONFLICT (host_id, batch_uid) DO NOTHING.
        builder.HasIndex(b => new { b.HostId, b.BatchUid }).IsUnique()
            .HasDatabaseName("uq_ingest_batch_host_batch_uid");
        builder.HasIndex(b => b.AlgorithmId).HasDatabaseName("ix_ingest_batch_algorithm_id");
        builder.HasOne<HostEntity>().WithMany().HasForeignKey(b => b.HostId)
            .HasConstraintName("fk_ingest_batch_host").OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CodecAlgorithmEntity>().WithMany().HasForeignKey(b => b.AlgorithmId)
            .HasConstraintName("fk_ingest_batch_codec_algorithm").OnDelete(DeleteBehavior.Restrict);
    }
}

public class MetricSampleConfiguration : IEntityTypeConfiguration<MetricSampleEntity>
{
    public void Configure(EntityTypeBuilder<MetricSampleEntity> builder)
    {
        builder.ToTable("metric_sample", "telemetry", t => t.HasCheckConstraint(
            "ck_metric_sample_kind", "kind IN (0, 1, 2)"));
        // The partitioning column must be part of the primary key for the hypertable.
        builder.HasKey(s => new { s.SeriesId, s.Ts }).HasName("pk_metric_sample");
        builder.Property(s => s.SeriesId).HasColumnName("series_id");
        builder.Property(s => s.Ts).HasColumnName("ts");
        builder.Property(s => s.Value).HasColumnName("value");
        builder.Property(s => s.Kind).HasColumnName("kind");

        builder.HasOne<MetricSeriesEntity>().WithMany().HasForeignKey(s => s.SeriesId)
            .HasConstraintName("fk_metric_sample_metric_series").OnDelete(DeleteBehavior.Restrict);
    }
}

public class BatchSeriesConfiguration : IEntityTypeConfiguration<BatchSeriesEntity>
{
    public void Configure(EntityTypeBuilder<BatchSeriesEntity> builder)
    {
        builder.ToTable("batch_series", "telemetry", t =>
        {
            t.HasCheckConstraint("ck_batch_series_epsilon", "epsilon >= 0");
            t.HasCheckConstraint(
                "ck_batch_series_counts",
                "raw_point_count >= 0 AND knot_count >= 0 AND anchor_count >= 0 AND encoded_bytes >= 0");
        });
        builder.HasKey(s => new { s.SeriesId, s.BatchId }).HasName("pk_batch_series");
        builder.Property(s => s.SeriesId).HasColumnName("series_id");
        builder.Property(s => s.BatchId).HasColumnName("batch_id");
        builder.Property(s => s.Epsilon).HasColumnName("epsilon");
        builder.Property(s => s.RawPointCount).HasColumnName("raw_point_count");
        builder.Property(s => s.KnotCount).HasColumnName("knot_count");
        builder.Property(s => s.AnchorCount).HasColumnName("anchor_count");
        builder.Property(s => s.EncodedBytes).HasColumnName("encoded_bytes");

        builder.HasIndex(s => s.BatchId).HasDatabaseName("ix_batch_series_batch_id");
        builder.HasOne<MetricSeriesEntity>().WithMany().HasForeignKey(s => s.SeriesId)
            .HasConstraintName("fk_batch_series_metric_series").OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<IngestBatchEntity>().WithMany().HasForeignKey(s => s.BatchId)
            .HasConstraintName("fk_batch_series_ingest_batch").OnDelete(DeleteBehavior.Restrict);
    }
}
