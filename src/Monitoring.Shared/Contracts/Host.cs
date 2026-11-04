namespace Monitoring.Shared.Contracts;

/// <summary>Body of <c>POST /api/hosts</c>.</summary>
public sealed record CreateHostRequest(string DisplayName);

/// <summary>Response of <c>POST /api/hosts</c>. The enrollment code is returned only once.</summary>
public sealed record CreateHostResponse(Guid HostId, string EnrollmentCode, DateTimeOffset ExpiresAt)
{
    public override string ToString() => $"CreateHostResponse {{ HostId = {HostId}, ExpiresAt = {ExpiresAt:O} }}";
}

/// <summary>Response of <c>POST /api/hosts/{id}/enrollment-codes</c>. The code is returned only once.</summary>
public sealed record EnrollmentCodeResponse(string EnrollmentCode, DateTimeOffset ExpiresAt)
{
    public override string ToString() => $"EnrollmentCodeResponse {{ ExpiresAt = {ExpiresAt:O} }}";
}
