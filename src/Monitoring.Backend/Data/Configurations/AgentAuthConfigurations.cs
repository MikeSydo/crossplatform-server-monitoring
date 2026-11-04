using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Monitoring.Backend.Data.Entities;

namespace Monitoring.Backend.Data.Configurations;

// created_by and revoked_by reference app_user and are added by the app_user migration (ARCHITECTURE.md section 5).
public class EnrollmentCodeConfiguration : IEntityTypeConfiguration<EnrollmentCodeEntity>
{
    public void Configure(EntityTypeBuilder<EnrollmentCodeEntity> builder)
    {
        builder.ToTable("enrollment_code", "app");
        builder.HasKey(c => c.Id).HasName("pk_enrollment_code");
        builder.Property(c => c.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(c => c.HostId).HasColumnName("host_id");
        builder.Property(c => c.CodeHash).HasColumnName("code_hash");
        builder.Property(c => c.ExpiresAt).HasColumnName("expires_at");
        builder.Property(c => c.UsedAt).HasColumnName("used_at");
        builder.Property(c => c.CreatedAt).HasColumnName("created_at");

        builder.HasIndex(c => c.CodeHash).IsUnique().HasDatabaseName("uq_enrollment_code_code_hash");
        builder.HasIndex(c => c.HostId).HasDatabaseName("ix_enrollment_code_host_id");
        builder.HasOne<HostEntity>().WithMany().HasForeignKey(c => c.HostId)
            .HasConstraintName("fk_enrollment_code_host").OnDelete(DeleteBehavior.Restrict);
    }
}

public class AgentCredentialConfiguration : IEntityTypeConfiguration<AgentCredentialEntity>
{
    public void Configure(EntityTypeBuilder<AgentCredentialEntity> builder)
    {
        builder.ToTable("agent_credential", "app");
        builder.HasKey(c => c.Id).HasName("pk_agent_credential");
        builder.Property(c => c.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(c => c.HostId).HasColumnName("host_id");
        builder.Property(c => c.SecretHash).HasColumnName("secret_hash");
        builder.Property(c => c.CreatedAt).HasColumnName("created_at");
        builder.Property(c => c.LastUsedAt).HasColumnName("last_used_at");
        builder.Property(c => c.RevokedAt).HasColumnName("revoked_at");

        // One host has at most one active credential (ARCHITECTURE.md section 4.2).
        builder.HasIndex(c => c.HostId).IsUnique().HasFilter("revoked_at IS NULL")
            .HasDatabaseName("ux_agent_credential_active_host");
        builder.HasOne<HostEntity>().WithMany().HasForeignKey(c => c.HostId)
            .HasConstraintName("fk_agent_credential_host").OnDelete(DeleteBehavior.Restrict);
    }
}
