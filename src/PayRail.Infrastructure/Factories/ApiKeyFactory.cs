using PayRail.Application.Abstractions.Factories;
using PayRail.Domain.Entities;
using PayRail.Domain.Exceptions;

namespace PayRail.Infrastructure.Factories;

public sealed class ApiKeyFactory : IApiKeyFactory
{
    public ApiKey Issue(User serviceAccount, string name, string keySha256, string keyPrefix, Guid? createdByUserId, DateTime createdOnUtc)
    {
        ArgumentNullException.ThrowIfNull(serviceAccount);
        if (!serviceAccount.IsServiceAccount)
        {
            throw new DomainException("An API key must act as a service account, not a person.");
        }

        if (keySha256 is not { Length: 64 })
        {
            throw new DomainException("The key hash must be a 64-character SHA-256 hex string.");
        }

        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(keyPrefix))
        {
            throw new DomainException("A key needs a name and a prefix.");
        }

        return new ApiKey
        {
            Id = Guid.CreateVersion7(new DateTimeOffset(DateTime.SpecifyKind(createdOnUtc, DateTimeKind.Utc))),
            TenantId = serviceAccount.TenantId,
            UserId = serviceAccount.Id,
            Name = name.Trim(),
            KeyPrefix = keyPrefix,
            KeySha256 = keySha256.ToUpperInvariant(),
            CreatedByUserId = createdByUserId,
            CreatedOnUtc = createdOnUtc,
        };
    }
}
