namespace Monitoring.Backend.Data.Entities;

/// <summary>One-time enrollment code. Only the SHA-256 hash of the code is stored.</summary>
public class EnrollmentCodeEntity
{
    public Guid Id { get; set; }
    public Guid HostId { get; set; }
    public required byte[] CodeHash { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? UsedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Agent token credential. Only the SHA-256 hash of the secret is stored.</summary>
public class AgentCredentialEntity
{
    public Guid Id { get; set; }
    public Guid HostId { get; set; }
    public required byte[] SecretHash { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? LastUsedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
}
