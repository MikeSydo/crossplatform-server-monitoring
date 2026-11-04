using Monitoring.Backend.Auth;

namespace Monitoring.Tests.Unit.Backend;

/// <summary>Token and code format and the hash comparison, without a database.</summary>
public class TokenFormatTests
{
    [Fact]
    public void Token_CarriesTheCredentialId_AndASecretThatMatchesItsHash()
    {
        var credentialId = Guid.NewGuid();

        var token = TokenFormat.CreateToken(credentialId, out var hash);

        Assert.StartsWith($"mst_{credentialId:N}.", token);
        Assert.True(TokenFormat.TryParse(token, out var parsedId, out var secret));
        Assert.Equal(credentialId, parsedId);
        Assert.Equal(43, secret.Length); // 256 bits in base64url without padding
        Assert.True(SecretHasher.Matches(secret, hash));
        Assert.False(SecretHasher.Matches(secret[..^1], hash));
    }

    [Fact]
    public void Tokens_AndCodes_AreRandom()
    {
        var id = Guid.NewGuid();

        Assert.NotEqual(TokenFormat.CreateToken(id, out _), TokenFormat.CreateToken(id, out _));
        Assert.NotEqual(TokenFormat.CreateEnrollmentCode(), TokenFormat.CreateEnrollmentCode());
        Assert.Equal(22, TokenFormat.CreateEnrollmentCode().Length); // 128 bits in base64url without padding
    }

    [Theory]
    [InlineData("")]
    [InlineData("mst_")]
    [InlineData("mst_0123456789abcdef0123456789abcdef")]
    [InlineData("mst_0123456789abcdef0123456789abcdef.")]
    [InlineData("mst_0123456789abcdef0123456789abcdeX.secret")]
    [InlineData("abc_0123456789abcdef0123456789abcdef.secret")]
    public void MalformedTokens_DoNotParse(string token) =>
        Assert.False(TokenFormat.TryParse(token, out _, out _));

    [Fact]
    public void Matches_RejectsWrongHashLengthAndEmptyOrHugeSecrets()
    {
        var hash = SecretHasher.Hash("secret");

        Assert.False(SecretHasher.Matches("secret", hash[..16]));
        Assert.False(SecretHasher.Matches("", hash));
        Assert.False(SecretHasher.Matches(new string('a', 1000), hash));
    }
}
