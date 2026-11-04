using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Monitoring.Backend.Auth;

/// <summary>
/// The <c>AgentToken</c> scheme: <c>Authorization: Bearer mst_...</c>. The token never appears in a
/// failure message, a log entry, or an exception.
/// </summary>
public sealed class AgentTokenAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    AgentTokenCache credentials)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    private const string BearerPrefix = "Bearer ";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization;
        if (header.Count != 1 || header[0] is not { } value
            || !value.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return AuthenticateResult.NoResult();
        }

        if (!TokenFormat.TryParse(value.AsSpan(BearerPrefix.Length).Trim(), out var credentialId, out _))
        {
            return AuthenticateResult.Fail("The agent token is malformed.");
        }

        var credential = await credentials.FindAsync(credentialId, Context.RequestAborted);

        // The secret is parsed again here because a span cannot live across the await above.
        TokenFormat.TryParse(value.AsSpan(BearerPrefix.Length).Trim(), out _, out var secret);
        if (credential is null || credential.IsRevoked || !SecretHasher.Matches(secret, credential.SecretHash))
        {
            return AuthenticateResult.Fail("The agent token is not valid.");
        }

        var identity = new ClaimsIdentity(
            [
                new Claim(AgentClaims.HostId, credential.HostId.ToString()),
                new Claim(AgentClaims.CredentialId, credentialId.ToString()),
            ],
            Scheme.Name);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
    }
}
