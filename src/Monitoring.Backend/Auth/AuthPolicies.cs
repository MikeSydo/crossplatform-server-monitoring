using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;

namespace Monitoring.Backend.Auth;

public static class AgentClaims
{
    public const string HostId = "host_id";
    public const string CredentialId = "credential_id";

    /// <summary>The host ID claim of an authenticated agent, or null.</summary>
    public static Guid? GetHostId(ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(HostId), out var hostId) ? hostId : null;
}

public static class AuthPolicies
{
    public const string AgentTokenScheme = "AgentToken";

    /// <summary>Agent routes: only the AgentToken scheme, and the token must carry a host ID.</summary>
    public const string AgentOnly = "AgentOnly";

    public static IServiceCollection AddMonitoringAuth(this IServiceCollection services)
    {
        services.AddMemoryCache();
        services.AddSingleton<AgentTokenCache>();

        // No default scheme: every endpoint group names its scheme through its policy (ARCHITECTURE.md section 2).
        services.AddAuthentication()
            .AddScheme<AuthenticationSchemeOptions, AgentTokenAuthenticationHandler>(AgentTokenScheme, null);
        services.AddAuthorizationBuilder()
            .AddPolicy(AgentOnly, policy => policy
                .AddAuthenticationSchemes(AgentTokenScheme)
                .RequireAuthenticatedUser()
                .RequireClaim(AgentClaims.HostId));
        return services;
    }
}
