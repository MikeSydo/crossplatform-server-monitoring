using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Monitoring.Backend.Data.Entities;

namespace Monitoring.Backend.Data.Configurations;

public class HostConfiguration : IEntityTypeConfiguration<HostEntity>
{
    public void Configure(EntityTypeBuilder<HostEntity> builder)
    {
        builder.ToTable("host", "app", t => t.HasCheckConstraint(
            "ck_host_status",
            "status IN ('Pending', 'Active', 'Revoked', 'Archived')"));

        builder.HasKey(h => h.Id).HasName("pk_host");
        builder.Property(h => h.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(h => h.DisplayName).HasColumnName("display_name");
        builder.Property(h => h.Hostname).HasColumnName("hostname");
        builder.Property(h => h.OsFamily).HasColumnName("os_family");
        builder.Property(h => h.OsVersion).HasColumnName("os_version");
        builder.Property(h => h.AgentVersion).HasColumnName("agent_version");
        builder.Property(h => h.Status).HasColumnName("status");
        builder.Property(h => h.CreatedAt).HasColumnName("created_at");
        builder.Property(h => h.EnrolledAt).HasColumnName("enrolled_at");
        builder.Property(h => h.LastSeenAt).HasColumnName("last_seen_at");
    }
}
