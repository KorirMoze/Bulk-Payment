using PayRail.Domain.Entities;
using PayRail.Domain.Enums;

namespace PayRail.Application.Identity.ApiKeys;

public sealed record ApiKeyView(Guid Id, string Name, string KeyPrefix, IReadOnlyList<UserRole> Roles, DateTime CreatedOnUtc, DateTime? RevokedOnUtc)
{
    public static ApiKeyView From(ApiKey key, User serviceAccount) =>
        new(key.Id, key.Name, key.KeyPrefix, serviceAccount.Roles.ToList(), key.CreatedOnUtc, key.RevokedOnUtc);
}
