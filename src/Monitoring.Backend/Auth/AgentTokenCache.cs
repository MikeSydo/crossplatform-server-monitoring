using Microsoft.Extensions.Caching.Memory;
using Npgsql;

namespace Monitoring.Backend.Auth;

/// <summary>What the token handler needs to know about a credential.</summary>
public sealed record AgentCredentialInfo(Guid HostId, byte[] SecretHash, bool IsRevoked);

/// <summary>
/// Credential lookup by ID, cached for 60 s (ARCHITECTURE.md section 2). Revocation evicts the entry,
/// so a revoked token fails on the next request. <c>last_used_at</c> is refreshed on every database load.
/// </summary>
public sealed class AgentTokenCache(NpgsqlDataSource dataSource, IMemoryCache cache, TimeProvider clock)
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);

    public async Task<AgentCredentialInfo?> FindAsync(Guid credentialId, CancellationToken cancellationToken)
    {
        if (cache.TryGetValue(Key(credentialId), out AgentCredentialInfo? cached))
        {
            return cached;
        }

        await using var command = dataSource.CreateCommand(
            """
            UPDATE app.agent_credential SET last_used_at = @now
            WHERE id = @id
            RETURNING host_id, secret_hash, revoked_at IS NOT NULL
            """);
        command.Parameters.AddWithValue("id", credentialId);
        command.Parameters.AddWithValue("now", clock.GetUtcNow());
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        AgentCredentialInfo? info = await reader.ReadAsync(cancellationToken)
            ? new AgentCredentialInfo(reader.GetGuid(0), reader.GetFieldValue<byte[]>(1), reader.GetBoolean(2))
            : null;

        // Unknown IDs are cached too, so random tokens cannot make every request hit the database.
        cache.Set(Key(credentialId), info, Lifetime);
        return info;
    }

    public void Evict(Guid credentialId) => cache.Remove(Key(credentialId));

    private static (string, Guid) Key(Guid credentialId) => ("agent_credential", credentialId);
}
