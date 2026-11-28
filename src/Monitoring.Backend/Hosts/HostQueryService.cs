using Monitoring.Backend.Data.Entities;
using Monitoring.Shared.Contracts;
using Npgsql;

namespace Monitoring.Backend.Hosts;

/// <summary>Read side of the host list and host detail.</summary>
public sealed class HostQueryService(NpgsqlDataSource dataSource, TimeProvider clock, IConfiguration configuration)
{
    private TimeSpan Threshold => TimeSpan.FromSeconds(
        configuration.GetValue("Hosts:OnlineThresholdSeconds", HostStatusCalculator.DefaultThresholdSeconds));

    public async Task<IReadOnlyList<HostSummary>> ListAsync(CancellationToken ct) =>
        await ListAsync(archivedOnly: false, ct);

    public async Task<IReadOnlyList<HostSummary>> ListAsync(bool archivedOnly, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var result = new List<HostSummary>();
        var sql = archivedOnly
            ? "SELECT id, display_name, hostname, os_family, status, last_seen_at FROM app.host WHERE status = @archived ORDER BY display_name, id"
            : "SELECT id, display_name, hostname, os_family, status, last_seen_at FROM app.host WHERE status <> @archived ORDER BY display_name, id";
        await using var command = dataSource.CreateCommand(sql);
        command.Parameters.AddWithValue("archived", HostStatus.Archived);
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var lastSeen = reader.IsDBNull(5) ? (DateTimeOffset?)null : reader.GetFieldValue<DateTimeOffset>(5);
            result.Add(new HostSummary(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                HostStatusCalculator.Compute(reader.GetString(4), lastSeen, now, Threshold),
                lastSeen));
        }

        return result;
    }

    public async Task<HostDetail?> GetAsync(Guid id, CancellationToken ct) =>
        await GetAsync(id, includeArchived: false, ct);

    public async Task<HostDetail?> GetAsync(Guid id, bool includeArchived, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var sql = includeArchived
            ? "SELECT id, display_name, hostname, os_family, os_version, agent_version, status, created_at, enrolled_at, last_seen_at FROM app.host WHERE id = @id"
            : "SELECT id, display_name, hostname, os_family, os_version, agent_version, status, created_at, enrolled_at, last_seen_at FROM app.host WHERE id = @id AND status <> @archived";
        await using var command = dataSource.CreateCommand(sql);
        command.Parameters.AddWithValue("id", id);
        if (!includeArchived)
        {
            command.Parameters.AddWithValue("archived", HostStatus.Archived);
        }

        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
        {
            return null;
        }

        var lastSeen = reader.IsDBNull(9) ? (DateTimeOffset?)null : reader.GetFieldValue<DateTimeOffset>(9);
        return new HostDetail(
            reader.GetGuid(0),
            reader.GetString(1),
            reader.IsDBNull(2) ? null : reader.GetString(2),
            reader.IsDBNull(3) ? null : reader.GetString(3),
            reader.IsDBNull(4) ? null : reader.GetString(4),
            reader.IsDBNull(5) ? null : reader.GetString(5),
            HostStatusCalculator.Compute(reader.GetString(6), lastSeen, now, Threshold),
            reader.GetFieldValue<DateTimeOffset>(7),
            reader.IsDBNull(8) ? null : reader.GetFieldValue<DateTimeOffset>(8),
            lastSeen);
    }
}
