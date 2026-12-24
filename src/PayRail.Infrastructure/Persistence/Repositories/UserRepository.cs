using Microsoft.EntityFrameworkCore;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Domain.Entities;

namespace PayRail.Infrastructure.Persistence.Repositories;

internal sealed class UserRepository(PayRailDbContext db) : IUserRepository
{
    public Task<User?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        db.Users.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<User?> FindByEmailAsync(string email, CancellationToken cancellationToken) =>
        db.Users.FirstOrDefaultAsync(x => x.Email == email, cancellationToken);

    public async Task<IReadOnlyList<User>> ListPeopleAsync(CancellationToken cancellationToken) =>
        await db.Users.AsNoTracking().Where(x => !x.IsServiceAccount).OrderBy(x => x.DisplayName).ToListAsync(cancellationToken);

    public void Add(User user) => db.Users.Add(user);
}
