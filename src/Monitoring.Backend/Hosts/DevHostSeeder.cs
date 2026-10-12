using Microsoft.EntityFrameworkCore;
using Monitoring.Backend.Data;
using Monitoring.Backend.Data.Entities;
using Monitoring.Shared.Contracts;

namespace Monitoring.Backend.Hosts;

// TODO(phase 2): remove with the open ingest endpoints. Real hosts come from enrollment (GOAL.md task 2.8).
/// <summary>Creates the two fixed development hosts that the mock feeder sends to. Development only.</summary>
public static class DevHostSeeder
{
    public static async Task SeedAsync(MonitoringDbContext db, TimeProvider clock, CancellationToken cancellationToken = default)
    {
        await EnsureAsync(db, DevHosts.Raw, "dev-raw", clock, cancellationToken);
        await EnsureAsync(db, DevHosts.Optimized, "dev-optimized", clock, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
    }

    private static async Task EnsureAsync(
        MonitoringDbContext db, Guid id, string displayName, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (await db.Hosts.AnyAsync(h => h.Id == id, cancellationToken))
        {
            return;
        }

        var now = clock.GetUtcNow();
        db.Hosts.Add(new HostEntity
        {
            Id = id,
            DisplayName = displayName,
            Status = HostStatus.Active,
            CreatedAt = now,
            EnrolledAt = now,
        });
    }
}
