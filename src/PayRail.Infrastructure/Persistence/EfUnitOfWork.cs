using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using PayRail.Application.Abstractions.Persistence;

namespace PayRail.Infrastructure.Persistence;

/// <summary>
/// EF Core unit of work. Translates provider errors into Application exceptions:
/// SQLSTATE 23505 → <see cref="DuplicateKeyException"/>; <c>xmin</c> conflict / 40001 / 40P01 →
/// <see cref="ConcurrencyConflictException"/>. On either, the change tracker is cleared.
/// </summary>
internal sealed class EfUnitOfWork(PayRailDbContext dbContext) : IUnitOfWork
{
    public async Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken)
    {
        var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        return new EfTransaction(transaction);
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            dbContext.ChangeTracker.Clear();
            throw new ConcurrencyConflictException("The row was modified by another transaction.", ex);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException pg)
        {
            dbContext.ChangeTracker.Clear();
            throw pg.SqlState switch
            {
                PostgresErrorCodes.UniqueViolation => new DuplicateKeyException(pg.ConstraintName, ex),
                PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected =>
                    new ConcurrencyConflictException($"Transaction conflict ({pg.SqlState}).", ex),
                _ => ex,
            };
        }
    }

    public void ClearChanges() => dbContext.ChangeTracker.Clear();

    private sealed class EfTransaction(IDbContextTransaction transaction) : IUnitOfWorkTransaction
    {
        public Task CommitAsync(CancellationToken cancellationToken) => transaction.CommitAsync(cancellationToken);

        public Task RollbackAsync(CancellationToken cancellationToken) => transaction.RollbackAsync(cancellationToken);

        public ValueTask DisposeAsync() => transaction.DisposeAsync();
    }
}
