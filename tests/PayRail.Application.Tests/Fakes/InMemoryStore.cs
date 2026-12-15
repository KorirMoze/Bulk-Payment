using PayRail.Application.Abstractions.Messaging;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Application.Abstractions.Providers;
using PayRail.Contracts;
using PayRail.Domain.Accounts;
using PayRail.Domain.Batches;
using PayRail.Domain.Ledger;
using PayRail.Domain.Payouts;

namespace PayRail.Application.Tests.Fakes;

/// <summary>
/// Minimal in-memory persistence for handler tests. Inbox/outbox rows are "flushed" on SaveChanges, where a
/// duplicate key raises <see cref="DuplicateKeyException"/> just like PostgreSQL.
/// </summary>
public sealed class InMemoryStore : IUnitOfWork, IInbox, IOutbox, IPayoutItemRepository, IFundingAccountRepository, ILedgerEntryRepository, IPayoutBatchRepository
{
    private readonly List<(Guid, string)> _pendingInbox = [];
    private readonly List<ITenantScopedEvent> _pendingOutbox = [];

    public HashSet<(Guid MessageId, string Consumer)> Inbox { get; } = [];

    public List<ITenantScopedEvent> Outbox { get; } = [];

    public Dictionary<Guid, PayoutItem> Items { get; } = [];

    public Dictionary<Guid, FundingAccount> Accounts { get; } = [];

    public List<LedgerEntry> Ledger { get; } = [];

    public Dictionary<Guid, PayoutBatch> Batches { get; } = [];

    public int Commits { get; private set; }

    public Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IUnitOfWorkTransaction>(new Transaction(this));

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        foreach (var key in _pendingInbox)
        {
            if (!Inbox.Add(key))
            {
                ClearChanges();
                throw new DuplicateKeyException("pk_inbox_messages", new InvalidOperationException("duplicate"));
            }
        }

        foreach (var e in _pendingOutbox)
        {
            if (Outbox.Any(o => o.EventId == e.EventId))
            {
                ClearChanges();
                throw new DuplicateKeyException("pk_outbox_messages", new InvalidOperationException("duplicate"));
            }

            Outbox.Add(e);
        }

        ClearChanges();
        return Task.CompletedTask;
    }

    public void ClearChanges()
    {
        _pendingInbox.Clear();
        _pendingOutbox.Clear();
    }

    void IInbox.Add(Guid messageId, string consumerName, Guid? tenantId) => _pendingInbox.Add((messageId, consumerName));

    void IOutbox.Add(ITenantScopedEvent integrationEvent) => _pendingOutbox.Add(integrationEvent);

    Task<PayoutItem?> IPayoutItemRepository.GetAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(Items.GetValueOrDefault(id));

    void IPayoutItemRepository.Add(PayoutItem item) => Items[item.Id] = item;

    Task<bool> IPayoutItemRepository.AnyWithFailureCodeAsync(Guid batchId, string failureCode, CancellationToken cancellationToken) =>
        Task.FromResult(Items.Values.Any(i => i.BatchId == batchId && i.FailureCode == failureCode));

    Task<IReadOnlyDictionary<PayoutStatus, int>> IPayoutItemRepository.CountByStatusAsync(Guid batchId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<PayoutStatus, int>>(Items.Values.Where(i => i.BatchId == batchId).GroupBy(i => i.Status).ToDictionary(g => g.Key, g => g.Count()));

    Task<IReadOnlyList<StuckPayoutItem>> IPayoutItemRepository.ListProcessingUpdatedBeforeAsync(DateTime updatedBeforeUtc, int limit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<StuckPayoutItem>>(Items.Values
            .Where(i => i.Status == PayoutStatus.Processing && i.UpdatedOnUtc < updatedBeforeUtc)
            .Take(limit)
            .Select(i => new StuckPayoutItem(i.Id, i.TenantId, i.BatchId, i.UpdatedOnUtc, i.ProviderReference))
            .ToList());

    Task<FundingAccount?> IFundingAccountRepository.GetAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(Accounts.GetValueOrDefault(id));

    void IFundingAccountRepository.Add(FundingAccount account) => Accounts[account.Id] = account;

    void ILedgerEntryRepository.Add(LedgerEntry entry) => Ledger.Add(entry);

    Task<PayoutBatch?> IPayoutBatchRepository.GetAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(Batches.GetValueOrDefault(id));

    void IPayoutBatchRepository.Add(PayoutBatch batch) => Batches[batch.Id] = batch;

    Task<IReadOnlyList<BatchRef>> IPayoutBatchRepository.ListByStatusAsync(IReadOnlyCollection<BatchStatus> statuses, int limit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<BatchRef>>(Batches.Values.Where(b => statuses.Contains(b.Status)).Take(limit).Select(b => new BatchRef(b.Id, b.TenantId)).ToList());

    private sealed class Transaction(InMemoryStore store) : IUnitOfWorkTransaction
    {
        public Task CommitAsync(CancellationToken cancellationToken)
        {
            store.Commits++;
            return Task.CompletedTask;
        }

        public Task RollbackAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

public sealed class FakeProvider : IPayoutProviderAdapter
{
    public Func<DisbursementRequest, DisbursementResult> Respond { get; set; } = r => DisbursementResult.Settled("REF-1");

    public ProviderStatusResult Status { get; set; } = new(ProviderPayoutState.Pending, null, null, null);

    public List<DisbursementRequest> Requests { get; } = [];

    public List<Guid> StatusQueries { get; } = [];

    public string ProviderCode => "fake";

    public Task<DisbursementResult> DisburseAsync(DisbursementRequest request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return Task.FromResult(Respond(request));
    }

    public Task<ProviderStatusResult> GetStatusAsync(Guid payoutItemId, CancellationToken cancellationToken)
    {
        StatusQueries.Add(payoutItemId);
        return Task.FromResult(Status);
    }
}
