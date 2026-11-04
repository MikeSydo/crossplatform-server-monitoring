using Microsoft.EntityFrameworkCore;
using Monitoring.Backend.Data.Entities;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace Monitoring.Backend.Data;

public class MonitoringDbContext(DbContextOptions<MonitoringDbContext> options) : DbContext(options)
{
    /// <summary>Keeps the migration history inside the <c>app</c> schema so <c>public</c> stays empty.</summary>
    public static void ConfigureNpgsql(NpgsqlDbContextOptionsBuilder npgsql) =>
        npgsql.MigrationsHistoryTable("__ef_migrations_history", "app");

    public DbSet<HostEntity> Hosts => Set<HostEntity>();
    public DbSet<EnrollmentCodeEntity> EnrollmentCodes => Set<EnrollmentCodeEntity>();
    public DbSet<AgentCredentialEntity> AgentCredentials => Set<AgentCredentialEntity>();
    public DbSet<MetricKindEntity> MetricKinds => Set<MetricKindEntity>();
    public DbSet<CodecAlgorithmEntity> CodecAlgorithms => Set<CodecAlgorithmEntity>();
    public DbSet<MetricSeriesEntity> MetricSeries => Set<MetricSeriesEntity>();
    public DbSet<IngestBatchEntity> IngestBatches => Set<IngestBatchEntity>();
    public DbSet<MetricSampleEntity> MetricSamples => Set<MetricSampleEntity>();
    public DbSet<BatchSeriesEntity> BatchSeries => Set<BatchSeriesEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(MonitoringDbContext).Assembly);
}
