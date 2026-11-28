namespace Monitoring.Shared.Contracts;

/// <summary>Body of <c>POST /api/hosts</c>.</summary>
public sealed record CreateHostRequest(string DisplayName);

/// <summary>Body of <c>DELETE /api/hosts/{id}</c>. The name is checked against the host before deletion.</summary>
public sealed record DeleteHostRequest(string ConfirmationName);

/// <summary>Response of <c>POST /api/hosts</c>. The enrollment code is returned only once.</summary>
public sealed record CreateHostResponse(Guid HostId, string EnrollmentCode, DateTimeOffset ExpiresAt)
{
    public override string ToString() => $"CreateHostResponse {{ HostId = {HostId}, ExpiresAt = {ExpiresAt:O} }}";
}

/// <summary>One row of <c>GET /api/hosts</c>. Status is Pending, Online, Offline, or Revoked.</summary>
public sealed record HostSummary(
    Guid Id, string DisplayName, string? Hostname, string? OsFamily, string Status, DateTimeOffset? LastSeenAt);

/// <summary>Response of <c>GET /api/hosts/{id}</c>.</summary>
public sealed record HostDetail(
    Guid Id,
    string DisplayName,
    string? Hostname,
    string? OsFamily,
    string? OsVersion,
    string? AgentVersion,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? EnrolledAt,
    DateTimeOffset? LastSeenAt);

/// <summary>Response of <c>POST /api/hosts/{id}/enrollment-codes</c>. The code is returned only once.</summary>
public sealed record EnrollmentCodeResponse(string EnrollmentCode, DateTimeOffset ExpiresAt)
{
    public override string ToString() => $"EnrollmentCodeResponse {{ ExpiresAt = {ExpiresAt:O} }}";
}
