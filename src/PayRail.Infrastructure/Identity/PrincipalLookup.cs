using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using PayRail.Application.Abstractions.Identity;
using PayRail.Application.Tenancy;
using PayRail.Infrastructure.Persistence;

namespace PayRail.Infrastructure.Identity;

/// <summary>
/// Resolves credentials to a tenant, user and roles. Each lookup opens its own scope in system scope, because the
/// tenant is what it is trying to find out. Results (including "not found") are cached for <see cref="CacheFor"/>, so
/// a revoked key or a role change reaches other API instances within that time; this instance invalidates at once.
/// </summary>
public sealed class PrincipalLookup(IServiceScopeFactory scopes, IMemoryCache cache) : IPrincipalLookup
{
    public static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(30);

    public Task<PrincipalSnapshot?> FindByApiKeyHashAsync(string keySha256, CancellationToken cancellationToken) =>
        CachedAsync(ApiKeyCacheKey(keySha256), async db =>
        {
            var hash = keySha256.ToUpperInvariant();
            var row = await (
                    from key in db.ApiKeys.AsNoTracking()
                    join user in db.Users.AsNoTracking() on key.UserId equals user.Id
                    where key.KeySha256 == hash && key.RevokedOnUtc == null && user.Active
                    select new { user.TenantId, user.Id, key.Name, user.Roles })
                .FirstOrDefaultAsync(cancellationToken);
            return row is null ? null : new PrincipalSnapshot(row.TenantId, row.Id, row.Name, row.Roles.ToHashSet());
        });

    public Task<PrincipalSnapshot?> FindUserAsync(Guid userId, CancellationToken cancellationToken) =>
        CachedAsync(UserCacheKey(userId), async db =>
        {
            var user = await db.Users.AsNoTracking()
                .Where(u => u.Id == userId && u.Active && !u.IsServiceAccount)
                .Select(u => new { u.TenantId, u.Id, u.DisplayName, u.Roles })
                .FirstOrDefaultAsync(cancellationToken);
            return user is null ? null : new PrincipalSnapshot(user.TenantId, user.Id, user.DisplayName, user.Roles.ToHashSet());
        });

    public void InvalidateUser(Guid userId) => cache.Remove(UserCacheKey(userId));

    public void InvalidateApiKey(string keySha256) => cache.Remove(ApiKeyCacheKey(keySha256));

    private static string UserCacheKey(Guid userId) => "payrail:principal:user:" + userId.ToString("N");

    private static string ApiKeyCacheKey(string keySha256) => "payrail:principal:key:" + keySha256.ToUpperInvariant();

    private async Task<PrincipalSnapshot?> CachedAsync(string cacheKey, Func<PayRailDbContext, Task<PrincipalSnapshot?>> load)
    {
        if (cache.TryGetValue(cacheKey, out PrincipalSnapshot? cached))
        {
            return cached;
        }

        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().UseSystemScope();
        var snapshot = await load(scope.ServiceProvider.GetRequiredService<PayRailDbContext>());
        cache.Set(cacheKey, snapshot, CacheFor);
        return snapshot;
    }
}
