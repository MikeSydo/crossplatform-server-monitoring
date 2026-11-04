using System.Buffers.Text;
using System.Security.Cryptography;

namespace Monitoring.Backend.Auth;

/// <summary>
/// Agent tokens <c>mst_&lt;credentialId&gt;.&lt;secret&gt;</c> with a 256-bit secret, and 128-bit enrollment
/// codes, both base64url without padding (ARCHITECTURE.md section 2).
/// </summary>
public static class TokenFormat
{
    public const string Prefix = "mst_";

    private const int SecretBytes = 32;
    private const int CodeBytes = 16;

    // 32 hex digits of the credential ID ("N" format).
    private const int IdChars = 32;

    /// <summary>Creates a token for a credential and returns the hash of its secret for storage.</summary>
    public static string CreateToken(Guid credentialId, out byte[] secretHash)
    {
        var secret = RandomText(SecretBytes);
        secretHash = SecretHasher.Hash(secret);
        return $"{Prefix}{credentialId:N}.{secret}";
    }

    public static string CreateEnrollmentCode() => RandomText(CodeBytes);

    /// <summary>Splits a token into its credential ID and secret without checking the secret.</summary>
    public static bool TryParse(ReadOnlySpan<char> token, out Guid credentialId, out ReadOnlySpan<char> secret)
    {
        credentialId = default;
        secret = default;
        if (!token.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var rest = token[Prefix.Length..];
        if (rest.Length <= IdChars + 1 || rest[IdChars] != '.'
            || !Guid.TryParseExact(rest[..IdChars], "N", out credentialId))
        {
            return false;
        }

        secret = rest[(IdChars + 1)..];
        return true;
    }

    private static string RandomText(int byteCount)
    {
        Span<byte> bytes = stackalloc byte[byteCount];
        RandomNumberGenerator.Fill(bytes);
        var text = Base64Url.EncodeToString(bytes);
        CryptographicOperations.ZeroMemory(bytes);
        return text;
    }
}
