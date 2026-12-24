using PayRail.Application.Abstractions.Factories;
using PayRail.Application.Identity;
using PayRail.Domain.Entities;
using PayRail.Domain.Enums;
using PayRail.Domain.Exceptions;
using PayRail.Domain.Services;

namespace PayRail.Infrastructure.Factories;

/// <summary>Ids are UUIDv7 (time-ordered): users are created once, by a person, so no deterministic id is needed.</summary>
public sealed class UserFactory : IUserFactory
{
    public User CreatePerson(Guid tenantId, string email, string displayName, IEnumerable<UserRole> roles, string passwordHash, DateTime createdOnUtc)
    {
        var normalized = IdentityRules.NormalizeEmail(email);
        if (normalized.Length == 0 || !normalized.Contains('@', StringComparison.Ordinal))
        {
            throw new DomainException("A valid email address is required.");
        }

        if (string.IsNullOrWhiteSpace(passwordHash))
        {
            throw new DomainException("A person needs a password.");
        }

        return New(tenantId, normalized, displayName, roles, passwordHash, isServiceAccount: false, createdOnUtc);
    }

    public User CreateServiceAccount(Guid tenantId, string name, IEnumerable<UserRole> roles, DateTime createdOnUtc) =>
        New(tenantId, email: null, name, roles, passwordHash: null, isServiceAccount: true, createdOnUtc);

    private static User New(Guid tenantId, string? email, string displayName, IEnumerable<UserRole> roles, string? passwordHash, bool isServiceAccount, DateTime createdOnUtc)
    {
        if (tenantId == Guid.Empty)
        {
            throw new DomainException("Tenant id is required.");
        }

        if (string.IsNullOrWhiteSpace(displayName))
        {
            throw new DomainException("A name is required.");
        }

        return new User
        {
            Id = Guid.CreateVersion7(new DateTimeOffset(DateTime.SpecifyKind(createdOnUtc, DateTimeKind.Utc))),
            TenantId = tenantId,
            Email = email,
            DisplayName = displayName.Trim(),
            PasswordHash = passwordHash,
            IsServiceAccount = isServiceAccount,
            Roles = UserStateService.NormalizeRoles(roles),
            Active = true,
            CreatedOnUtc = createdOnUtc,
        };
    }
}
