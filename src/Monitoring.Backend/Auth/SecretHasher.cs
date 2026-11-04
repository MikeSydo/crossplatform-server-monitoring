using System.Security.Cryptography;
using System.Text;

namespace Monitoring.Backend.Auth;

/// <summary>SHA-256 of enrollment codes and agent secrets. Only these hashes are stored (ARCHITECTURE.md section 2).</summary>
public static class SecretHasher
{
    public const int HashSize = SHA256.HashSizeInBytes;

    // Codes and secrets are short ASCII strings, so a stack buffer avoids allocating for the bytes.
    private const int MaxSecretChars = 128;

    public static byte[] Hash(ReadOnlySpan<char> secret)
    {
        var hash = new byte[HashSize];
        Hash(secret, hash);
        return hash;
    }

    /// <summary>Compares in fixed time, so the comparison does not leak how many leading bytes match.</summary>
    public static bool Matches(ReadOnlySpan<char> secret, ReadOnlySpan<byte> expectedHash)
    {
        if (secret.Length is 0 or > MaxSecretChars || expectedHash.Length != HashSize)
        {
            return false;
        }

        Span<byte> actual = stackalloc byte[HashSize];
        Hash(secret, actual);
        return CryptographicOperations.FixedTimeEquals(actual, expectedHash);
    }

    private static void Hash(ReadOnlySpan<char> secret, Span<byte> destination)
    {
        if (secret.Length > MaxSecretChars)
        {
            throw new ArgumentException("The secret is too long.", nameof(secret));
        }

        Span<byte> bytes = stackalloc byte[MaxSecretChars * 3];
        var length = Encoding.UTF8.GetBytes(secret, bytes);
        SHA256.HashData(bytes[..length], destination);
        CryptographicOperations.ZeroMemory(bytes[..length]);
    }
}
