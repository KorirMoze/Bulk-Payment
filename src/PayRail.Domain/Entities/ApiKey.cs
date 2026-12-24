using PayRail.Domain.Common;

namespace PayRail.Domain.Entities;

/// <summary>
/// A machine credential. It acts as its service-account <see cref="User"/>, so it goes through the same role checks as
/// a person. Only the SHA-256 of the key is stored; the key itself is shown once, when it is issued. Created by
/// <c>ApiKeyFactory</c>; revoked only through <see cref="Services.ApiKeyStateService"/>.
/// </summary>
public sealed class ApiKey : ITenantOwned
{
    internal ApiKey()
    {
        Name = string.Empty;
        KeyPrefix = string.Empty;
        KeySha256 = string.Empty;
    }

    public Guid Id { get; internal init; }

    public Guid TenantId { get; internal init; }

    /// <summary>The service account this key acts as.</summary>
    public Guid UserId { get; internal init; }

    public string Name { get; internal init; }

    /// <summary>The first characters of the key, safe to show so people can tell keys apart.</summary>
    public string KeyPrefix { get; internal init; }

    /// <summary>Upper-case hex SHA-256 of the key.</summary>
    public string KeySha256 { get; internal init; }

    public Guid? CreatedByUserId { get; internal init; }

    public DateTime CreatedOnUtc { get; internal init; }

    public DateTime? RevokedOnUtc { get; internal set; }

    public uint Version { get; private set; }
}
