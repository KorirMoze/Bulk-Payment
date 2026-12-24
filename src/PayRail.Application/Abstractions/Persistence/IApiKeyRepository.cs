using PayRail.Domain.Entities;

namespace PayRail.Application.Abstractions.Persistence;

public interface IApiKeyRepository
{
    Task<ApiKey?> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Every key in the tenant, newest first, with its service account's roles.</summary>
    Task<IReadOnlyList<(ApiKey Key, User ServiceAccount)>> ListAsync(CancellationToken cancellationToken);

    void Add(ApiKey key);
}
