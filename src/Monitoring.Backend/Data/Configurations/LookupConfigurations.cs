using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Monitoring.Backend.Data.Entities;
using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;

namespace Monitoring.Backend.Data.Configurations;

public class MetricKindConfiguration : IEntityTypeConfiguration<MetricKindEntity>
{
    public void Configure(EntityTypeBuilder<MetricKindEntity> builder)
    {
        builder.ToTable("metric_kind", "telemetry");
        builder.HasKey(k => k.Id).HasName("pk_metric_kind");
        builder.Property(k => k.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(k => k.Code).HasColumnName("code");
        builder.Property(k => k.Unit).HasColumnName("unit");
        builder.Property(k => k.Description).HasColumnName("description");
        builder.HasIndex(k => k.Code).IsUnique().HasDatabaseName("uq_metric_kind_code");

        builder.HasData(
            Kind(MetricKind.CpuUsage, "cpu.usage", "percent"),
            Kind(MetricKind.MemUsed, "mem.used", "percent"),
            Kind(MetricKind.DiskUsed, "disk.used", "percent"),
            Kind(MetricKind.NetRx, "net.rx", "bytes_per_second"),
            Kind(MetricKind.NetTx, "net.tx", "bytes_per_second"));
    }

    private static MetricKindEntity Kind(MetricKind id, string code, string unit) =>
        new() { Id = (short)id, Code = code, Unit = unit };
}

public class CodecAlgorithmConfiguration : IEntityTypeConfiguration<CodecAlgorithmEntity>
{
    public void Configure(EntityTypeBuilder<CodecAlgorithmEntity> builder)
    {
        builder.ToTable("codec_algorithm", "telemetry", t => t.HasCheckConstraint(
            "ck_codec_algorithm_reconstruction",
            "reconstruction IN ('none', 'linear', 'step')"));
        builder.HasKey(a => a.Id).HasName("pk_codec_algorithm");
        builder.Property(a => a.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(a => a.Code).HasColumnName("code");
        builder.Property(a => a.Reconstruction).HasColumnName("reconstruction");
        builder.HasIndex(a => a.Code).IsUnique().HasDatabaseName("uq_codec_algorithm_code");

        builder.HasData(
            Algorithm(AlgorithmId.Raw, "raw", "none"),
            Algorithm(AlgorithmId.Swing, "swing", "linear"),
            Algorithm(AlgorithmId.Deadband, "deadband", "step"),
            Algorithm(AlgorithmId.Gorilla, "gorilla", "linear"));
    }

    private static CodecAlgorithmEntity Algorithm(AlgorithmId id, string code, string reconstruction) =>
        new() { Id = (short)id, Code = code, Reconstruction = reconstruction };
}
