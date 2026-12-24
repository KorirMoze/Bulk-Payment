using PayRail.Domain.Entities;
using PayRail.Domain.Enums;

namespace PayRail.Application.Abstractions.Factories;

/// <summary>Creates users. Implemented by <c>UserFactory</c> in PayRail.Infrastructure.</summary>
public interface IUserFactory
{
    /// <summary>A person who signs in with <paramref name="email"/> (normalized to lower case).</summary>
    User CreatePerson(Guid tenantId, string email, string displayName, IEnumerable<UserRole> roles, string passwordHash, DateTime createdOnUtc);

    /// <summary>The account an API key acts as. It has no email or password.</summary>
    User CreateServiceAccount(Guid tenantId, string name, IEnumerable<UserRole> roles, DateTime createdOnUtc);
}
