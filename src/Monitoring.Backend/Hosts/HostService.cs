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

    /// <summary>Archives the host, revokes active credentials, and marks the host Archived. Returns false for an unknown or archived host.</summary>
    public async Task<bool> ArchiveAsync(Guid hostId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        if (!await LockLiveHostAsync(connection, hostId, ct))
        {
            return false;
        }

        var revoked = await EnrollmentService.RevokeActiveCredentialsAsync(connection, hostId, now, ct);
        await using (var command = new NpgsqlCommand("UPDATE app.host SET status = @archived WHERE id = @id", connection))
        {
            command.Parameters.AddWithValue("archived", HostStatus.Archived);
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

    /// <summary>Restores an archived host to Revoked (if enrolled previously) or Pending (if never enrolled).</summary>
    public async Task<bool> UnarchiveAsync(Guid hostId, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        await using var selectCmd = new NpgsqlCommand(
            "SELECT enrolled_at FROM app.host WHERE id = @id AND status = @archived FOR UPDATE", connection);
        selectCmd.Parameters.AddWithValue("id", hostId);
        selectCmd.Parameters.AddWithValue("archived", HostStatus.Archived);
        await using var reader = await selectCmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
        {
            return false;
        }

        var enrolledAt = reader.IsDBNull(0) ? (DateTimeOffset?)null : reader.GetFieldValue<DateTimeOffset>(0);
        await reader.CloseAsync();

        var targetStatus = enrolledAt.HasValue ? HostStatus.Revoked : HostStatus.Pending;

        await using var updateCmd = new NpgsqlCommand(
            "UPDATE app.host SET status = @status WHERE id = @id", connection);
        updateCmd.Parameters.AddWithValue("status", targetStatus);
        updateCmd.Parameters.AddWithValue("id", hostId);
        await updateCmd.ExecuteNonQueryAsync(ct);

        await transaction.CommitAsync(ct);
        return true;
    }

    /// <summary>Permanently deletes a host and all dependent data after exact-name confirmation.</summary>
    public async Task<DeleteHostResult> DeleteAsync(Guid hostId, string confirmationName, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        await using var checkCmd = new NpgsqlCommand("SELECT display_name FROM app.host WHERE id = @id FOR UPDATE", connection);
        checkCmd.Parameters.AddWithValue("id", hostId);
        var displayName = (string?)await checkCmd.ExecuteScalarAsync(ct);
        if (displayName is null)
        {
            return DeleteHostResult.NotFound;
        }

        if (!string.Equals(displayName, confirmationName, StringComparison.Ordinal))
        {
            return DeleteHostResult.ConfirmationMismatch;
        }

        await using (var samples = new NpgsqlCommand(
            """
            DELETE FROM telemetry.metric_sample sample
            USING telemetry.metric_series series
            WHERE sample.series_id = series.id AND series.host_id = @id
            """,
            connection))
        {
            samples.Parameters.AddWithValue("id", hostId);
            await samples.ExecuteNonQueryAsync(ct);
        }

        await using (var batchSeries = new NpgsqlCommand(
            """
            DELETE FROM telemetry.batch_series batch_series
            USING telemetry.metric_series series
            WHERE batch_series.series_id = series.id AND series.host_id = @id
            """,
            connection))
        {
            batchSeries.Parameters.AddWithValue("id", hostId);
            await batchSeries.ExecuteNonQueryAsync(ct);
        }

        await ExecuteDeleteAsync(connection, "DELETE FROM telemetry.ingest_batch WHERE host_id = @id", hostId, ct);
        await ExecuteDeleteAsync(connection, "DELETE FROM telemetry.metric_series WHERE host_id = @id", hostId, ct);
        await ExecuteDeleteAsync(connection, "DELETE FROM app.enrollment_code WHERE host_id = @id", hostId, ct);

        var credentialIds = new List<Guid>();
        await using (var deleteCredentials = new NpgsqlCommand(
            "DELETE FROM app.agent_credential WHERE host_id = @id RETURNING id", connection))
        {
            deleteCredentials.Parameters.AddWithValue("id", hostId);
            await using var reader = await deleteCredentials.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                credentialIds.Add(reader.GetGuid(0));
            }
        }

        await ExecuteDeleteAsync(connection, "DELETE FROM app.host WHERE id = @id", hostId, ct);
        await transaction.CommitAsync(ct);
        foreach (var credentialId in credentialIds)
        {
            tokenCache.Evict(credentialId);
        }

        return DeleteHostResult.Success;
    }

    private static async Task ExecuteDeleteAsync(
        NpgsqlConnection connection, string sql, Guid hostId, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("id", hostId);
        await command.ExecuteNonQueryAsync(ct);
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

public enum DeleteHostResult
{
    Success,
    NotFound,
    ConfirmationMismatch
}
