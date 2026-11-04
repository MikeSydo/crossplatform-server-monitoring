using Monitoring.Backend.Auth;
using Monitoring.Backend.Data.Entities;
using Monitoring.Backend.Enrollment;
using Monitoring.Shared.Contracts;
using Npgsql;

namespace Monitoring.Backend.Hosts;

/// <summary>Host creation, new enrollment codes, and token revocation (ARCHITECTURE.md sections 4.2 and 4.5).</summary>
public sealed class HostService(NpgsqlDataSource dataSource, AgentTokenCache tokenCache, TimeProvider clock)
{
    /// <summary>Creates a pending host with its first enrollment code.</summary>
    public async Task<CreateHostResponse> CreateAsync(string displayName, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var hostId = Guid.CreateVersion7();
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using (var command = new NpgsqlCommand(
            "INSERT INTO app.host (id, display_name, status, created_at) VALUES (@id, @display_name, @status, @now)",
            connection))
        {
            command.Parameters.AddWithValue("id", hostId);
            command.Parameters.AddWithValue("display_name", displayName);
            command.Parameters.AddWithValue("status", HostStatus.Pending);
            command.Parameters.AddWithValue("now", now);
            await command.ExecuteNonQueryAsync(ct);
        }

        var code = await EnrollmentService.IssueCodeAsync(connection, hostId, now, ct);
        await transaction.CommitAsync(ct);
        return new CreateHostResponse(hostId, code.EnrollmentCode, code.ExpiresAt);
    }

    /// <summary>Issues a new code for a host that is not archived, or returns null.</summary>
    public async Task<EnrollmentCodeResponse?> IssueCodeAsync(Guid hostId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        if (!await LockLiveHostAsync(connection, hostId, ct))
        {
            return null;
        }

        var code = await EnrollmentService.IssueCodeAsync(connection, hostId, now, ct);
        await transaction.CommitAsync(ct);
        return code;
    }

    /// <summary>Revokes the host's token and marks the host Revoked. Returns false for an unknown or archived host.</summary>
    public async Task<bool> RevokeAsync(Guid hostId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        if (!await LockLiveHostAsync(connection, hostId, ct))
        {
            return false;
        }

        var revoked = await EnrollmentService.RevokeActiveCredentialsAsync(connection, hostId, now, ct);
        await using (var command = new NpgsqlCommand("UPDATE app.host SET status = @revoked WHERE id = @id", connection))
        {
            command.Parameters.AddWithValue("revoked", HostStatus.Revoked);
            command.Parameters.AddWithValue("id", hostId);
            await command.ExecuteNonQueryAsync(ct);
        }

        await transaction.CommitAsync(ct);
        foreach (var id in revoked)
        {
            tokenCache.Evict(id);
        }

        return true;
    }

    private static async Task<bool> LockLiveHostAsync(NpgsqlConnection connection, Guid hostId, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(
            "SELECT 1 FROM app.host WHERE id = @id AND status <> @archived FOR UPDATE", connection);
        command.Parameters.AddWithValue("id", hostId);
        command.Parameters.AddWithValue("archived", HostStatus.Archived);
        return await command.ExecuteScalarAsync(ct) is not null;
    }
}
