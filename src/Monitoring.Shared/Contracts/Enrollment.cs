namespace Monitoring.Shared.Contracts;

// The code and the token are secrets, so ToString leaves them out of logs and exception messages.

/// <summary>Body of <c>POST /api/agent/enroll</c>.</summary>
public sealed record EnrollRequest(string Code, string? Hostname, string? OsFamily, string? OsVersion, string? AgentVersion)
{
    public override string ToString() =>
        $"EnrollRequest {{ Hostname = {Hostname}, OsFamily = {OsFamily}, OsVersion = {OsVersion}, AgentVersion = {AgentVersion} }}";
}

/// <summary>Response of <c>POST /api/agent/enroll</c>. The token is returned only once.</summary>
public sealed record EnrollResponse(Guid HostId, string Token)
{
    public override string ToString() => $"EnrollResponse {{ HostId = {HostId} }}";
}
