using PayRail.Application.Abstractions.Identity;
using PayRail.Application.Identity;
using PayRail.Infrastructure.Identity;

namespace PayRail.Application.Tests.Identity;

public sealed class PasswordAndKeyHashingTests
{
    private readonly Pbkdf2PasswordHasher _hasher = new();

    [Fact]
    public void A_hash_verifies_only_the_right_password_and_is_salted()
    {
        var first = _hasher.Hash("correct horse battery");
        var second = _hasher.Hash("correct horse battery");

        Assert.NotEqual(first, second);
        Assert.StartsWith("pbkdf2-sha256$600000$", first, StringComparison.Ordinal);
        Assert.Equal(PasswordVerification.Success, _hasher.Verify(first, "correct horse battery"));
        Assert.Equal(PasswordVerification.Failed, _hasher.Verify(first, "correct horse battery!"));
    }

    [Fact]
    public void A_hash_with_fewer_iterations_still_verifies_but_asks_for_a_rehash()
    {
        var parts = _hasher.Hash("old password 123").Split('$');
        // Re-derive the same password with 1,000 iterations to simulate an older hash.
        var salt = Convert.FromBase64String(parts[2]);
        var weak = System.Security.Cryptography.Rfc2898DeriveBytes.Pbkdf2(
            System.Text.Encoding.UTF8.GetBytes("old password 123"), salt, 1_000, System.Security.Cryptography.HashAlgorithmName.SHA256, 32);
        var older = $"pbkdf2-sha256$1000${parts[2]}${Convert.ToBase64String(weak)}";

        Assert.Equal(PasswordVerification.SuccessRehashNeeded, _hasher.Verify(older, "old password 123"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("plain-text")]
    [InlineData("pbkdf2-sha256$abc$AAAA$AAAA")]
    [InlineData("pbkdf2-sha256$1000$not-base64$AAAA")]
    [InlineData("bcrypt$10$AAAA$AAAA")]
    public void A_malformed_hash_fails_instead_of_throwing(string stored) =>
        Assert.Equal(PasswordVerification.Failed, _hasher.Verify(stored, "anything"));

    [Fact]
    public void Generated_api_keys_are_prefixed_unique_and_hash_to_64_hex_characters()
    {
        var a = ApiKeyHash.Generate();
        var b = ApiKeyHash.Generate();

        Assert.StartsWith(ApiKeyHash.Prefix, a, StringComparison.Ordinal);
        Assert.NotEqual(a, b);
        Assert.Matches("^[0-9A-F]{64}$", ApiKeyHash.Compute(a));
        Assert.Equal(ApiKeyHash.Compute(a), ApiKeyHash.Compute(a));
    }
}
