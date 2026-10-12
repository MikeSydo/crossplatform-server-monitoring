namespace Monitoring.Backend.Data.Entities;

public static class HostStatus
{
    public const string Pending = "Pending";
    public const string Active = "Active";
    public const string Revoked = "Revoked";
    public const string Archived = "Archived";
}

public class HostEntity
{
    public Guid Id { get; set; }
    public required string DisplayName { get; set; }
    public string? Hostname { get; set; }
    public string? OsFamily { get; set; }
    public string? OsVersion { get; set; }
    public string? AgentVersion { get; set; }
    public required string Status { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? EnrolledAt { get; set; }
    public DateTimeOffset? LastSeenAt { get; set; }
}
