using System.Security.Cryptography;
using System.Text;

namespace PayRail.Application.Identity;

/// <summary>API keys are stored and looked up by this hash, never in clear text.</summary>
public static class ApiKeyHash
{
    public const string Prefix = "prk_";

    /// <summary>Upper-case hex SHA-256 of the UTF-8 key.</summary>
    public static string Compute(string apiKey) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(apiKey)));

    /// <summary>A new key: <c>prk_</c> + 32 random bytes, base64url. 256 bits, so a plain hash is enough.</summary>
    public static string Generate() =>
        Prefix + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
