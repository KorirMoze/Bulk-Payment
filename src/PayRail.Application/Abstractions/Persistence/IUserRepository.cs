using PayRail.Domain.Entities;

namespace PayRail.Application.Abstractions.Persistence;

public interface IUserRepository
{
    Task<User?> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Looks up a person by normalized (lower-case) email.</summary>
    Task<User?> FindByEmailAsync(string email, CancellationToken cancellationToken);

    /// <summary>People in the tenant (service accounts excluded), by display name.</summary>
    Task<IReadOnlyList<User>> ListPeopleAsync(CancellationToken cancellationToken);

    void Add(User user);
}
