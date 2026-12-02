using Monitoring.Backend.Auth;
using Monitoring.Backend.Data.Entities;
using Monitoring.Shared.Contracts;
using Npgsql;

namespace Monitoring.Backend.Enrollment;

/// <summary>Issues one-time enrollment codes and redeems them for agent tokens (ARCHITECTURE.md section 4.2).</summary>
public sealed class EnrollmentService(NpgsqlDataSource dataSource, AgentTokenCache tokenCache, TimeProvider clock)
{
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(30);

    private const int MaxMetadataLength = 200;

    /// <summary>Stores the hash of a new code for the host and returns the plain code once.</summary>
    public static async Task<EnrollmentCodeResponse> IssueCodeAsync(
        NpgsqlConnection connection, Guid hostId, DateTimeOffset now, CancellationToken ct)
    {
        var code = TokenFormat.CreateEnrollmentCode();
        var expiresAt = now + CodeLifetime;
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO app.enrollment_code (id, host_id, code_hash, expires_at, created_at)
            VALUES (@id, @host_id, @code_hash, @expires_at, @created_at)
            """,
            connection);
        command.Parameters.AddWithValue("id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("host_id", hostId);
        command.Parameters.AddWithValue("code_hash", SecretHasher.Hash(code));
        command.Parameters.AddWithValue("expires_at", expiresAt);
        command.Parameters.AddWithValue("created_at", now);
        await command.ExecuteNonQueryAsync(ct);
        return new EnrollmentCodeResponse(code, expiresAt);
    }

    /// <summary>
    /// Consumes the code and creates the host's only active credential in one transaction. A code that is
    /// unknown, used, expired, or belongs to an archived host gives null. An earlier active credential
    /// of the host is revoked, so re-enrollment replaces the token.
    /// </summary>
    public async Task<EnrollResponse?> RedeemAsync(EnrollRequest request, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        // Lock the host before the code. Deletion and code issuance use the same order, preventing
        // a host-delete/code-redemption deadlock and serializing all enrollment changes for the host.
        Guid hostId;
        await using (var select = new NpgsqlCommand(
            """
            SELECT host_id FROM app.enrollment_code WHERE code_hash = @code_hash
            """,
            connection))
        {
            select.Parameters.AddWithValue("code_hash", SecretHasher.Hash(request.Code));
            var result = await select.ExecuteScalarAsync(ct);
            if (result is not Guid foundHostId)
            {
                return null;
            }

            hostId = foundHostId;
        }

        await using (var lockHost = new NpgsqlCommand(
            "SELECT status FROM app.host WHERE id = @id FOR UPDATE", connection))
        {
            lockHost.Parameters.AddWithValue("id", hostId);
            var status = (string?)await lockHost.ExecuteScalarAsync(ct);
            if (status is null || status == HostStatus.Archived)
            {
                return null;
            }
        }

        Guid codeId;
        await using (var selectCode = new NpgsqlCommand(
            """
            SELECT id FROM app.enrollment_code
            WHERE host_id = @host_id AND code_hash = @code_hash AND used_at IS NULL AND expires_at > @now
            FOR UPDATE
            """,
            connection))
        {
            selectCode.Parameters.AddWithValue("host_id", hostId);
            selectCode.Parameters.AddWithValue("code_hash", SecretHasher.Hash(request.Code));
            selectCode.Parameters.AddWithValue("now", now);
            var result = await selectCode.ExecuteScalarAsync(ct);
            if (result is not Guid foundCodeId)
            {
                return null;
            }

            codeId = foundCodeId;
            await ExecuteAsync(connection, "UPDATE app.enrollment_code SET used_at = @now WHERE id = @id", ct,
                ("now", now), ("id", codeId));
        }

        var revoked = await RevokeActiveCredentialsAsync(connection, hostId, now, ct);

        var credentialId = Guid.CreateVersion7();
        var token = TokenFormat.CreateToken(credentialId, out var secretHash);
        await ExecuteAsync(
            connection,
            """
            INSERT INTO app.agent_credential (id, host_id, secret_hash, created_at)
            VALUES (@id, @host_id, @secret_hash, @now)
            """,
            ct,
            ("id", credentialId), ("host_id", hostId), ("secret_hash", secretHash), ("now", now));
        await ExecuteAsync(
            connection,
            """
            UPDATE app.host
            SET status = @active, enrolled_at = @now, hostname = @hostname, os_family = @os_family,
                os_version = @os_version, agent_version = @agent_version
            WHERE id = @id
            """,
            ct,
            ("active", HostStatus.Active),
            ("now", now),
            ("hostname", Metadata(request.Hostname)),
            ("os_family", Metadata(request.OsFamily)),
            ("os_version", Metadata(request.OsVersion)),
            ("agent_version", Metadata(request.AgentVersion)),
            ("id", hostId));

        await transaction.CommitAsync(ct);
        foreach (var id in revoked)
        {
            tokenCache.Evict(id);
        }

        return new EnrollResponse(hostId, token);
    }

    /// <summary>Sets revoked_at on the active credentials of a host and returns their IDs for cache eviction.</summary>
    public static async Task<List<Guid>> RevokeActiveCredentialsAsync(
        NpgsqlConnection connection, Guid hostId, DateTimeOffset now, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(
            "UPDATE app.agent_credential SET revoked_at = @now WHERE host_id = @host_id AND revoked_at IS NULL RETURNING id",
            connection);
        command.Parameters.AddWithValue("now", now);
        command.Parameters.AddWithValue("host_id", hostId);
        var ids = new List<Guid>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            ids.Add(reader.GetGuid(0));
        }

        return ids;
    }

    // Host metadata comes from the agent, so it is bounded before it is stored.
    private static object Metadata(string? value)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return DBNull.Value;
        }

        return trimmed.Length > MaxMetadataLength ? trimmed[..MaxMetadataLength] : trimmed;
    }

    private static async Task ExecuteAsync(
        NpgsqlConnection connection, string sql, CancellationToken ct, params (string Name, object Value)[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await command.ExecuteNonQueryAsync(ct);
    }
}
