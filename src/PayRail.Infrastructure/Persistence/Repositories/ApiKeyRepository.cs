using Microsoft.EntityFrameworkCore;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Domain.Entities;

namespace PayRail.Infrastructure.Persistence.Repositories;

internal sealed class ApiKeyRepository(PayRailDbContext db) : IApiKeyRepository
{
    public Task<ApiKey?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        db.ApiKeys.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public async Task<IReadOnlyList<(ApiKey Key, User ServiceAccount)>> ListAsync(CancellationToken cancellationToken)
    {
        var rows = await (
                from key in db.ApiKeys.AsNoTracking()
                join user in db.Users.AsNoTracking() on key.UserId equals user.Id
                orderby key.CreatedOnUtc descending
                select new { key, user })
            .ToListAsync(cancellationToken);
        return rows.Select(r => (r.key, r.user)).ToList();
    }

    public void Add(ApiKey key) => db.ApiKeys.Add(key);
}
