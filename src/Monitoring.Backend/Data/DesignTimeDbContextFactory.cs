using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Monitoring.Backend.Data;

/// <summary>Used only by <c>dotnet ef</c> to scaffold migrations. It never opens a connection, so the connection string carries no credentials.</summary>
public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<MonitoringDbContext>
{
    public MonitoringDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<MonitoringDbContext>()
            .UseNpgsql("Host=localhost;Database=monitoring_design_time", MonitoringDbContext.ConfigureNpgsql)
            .Options);
}
