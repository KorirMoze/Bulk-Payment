namespace PayRail.Application.Abstractions.Persistence;

/// <summary>
/// Local ACID transaction over every aggregate, ledger entry, inbox and outbox row (§1.3).
/// <see cref="SaveChangesAsync"/> throws <see cref="DuplicateKeyException"/> or
/// <see cref="ConcurrencyConflictException"/>; after either, the transaction must be rolled back and
/// <see cref="ClearChanges"/> called before retrying.
/// </summary>
public interface IUnitOfWork
{
    Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken);

    Task SaveChangesAsync(CancellationToken cancellationToken);

    /// <summary>Detaches every tracked entity so the next attempt reloads fresh state.</summary>
    void ClearChanges();
}

public interface IUnitOfWorkTransaction : IAsyncDisposable
{
    Task CommitAsync(CancellationToken cancellationToken);

    Task RollbackAsync(CancellationToken cancellationToken);
}
