using Microsoft.EntityFrameworkCore;
using PayRail.Application.Abstractions.Tenancy;
using PayRail.Domain.Entities;
using PayRail.Infrastructure.Persistence.Outbox;

namespace PayRail.Infrastructure.Persistence;

/// <summary>
/// Single PostgreSQL context. Every tenant-owned entity gets a global query filter on <c>tenant_id</c>;
/// the same tenant is pushed into the session (<c>app.tenant_id</c>) for row-level security, so a missed
/// filter still cannot leak rows across tenants (§11.6.1).
/// </summary>
public sealed class PayRailDbContext : DbContext
{
    public const string SystemTenantSessionValue = "*";

    private readonly ITenantContext _tenant;

    public PayRailDbContext(DbContextOptions<PayRailDbContext> options, ITenantContext tenant)
        : base(options)
    {
        _tenant = tenant;
    }

    public DbSet<FundingAccount> FundingAccounts => Set<FundingAccount>();

    public DbSet<PayoutBatch> PayoutBatches => Set<PayoutBatch>();

    public DbSet<PayoutItem> PayoutItems => Set<PayoutItem>();

    public DbSet<BulkImportChunk> BulkImportChunks => Set<BulkImportChunk>();

    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();

    public DbSet<PayoutBatchStatusChange> PayoutBatchStatusChanges => Set<PayoutBatchStatusChange>();

    public DbSet<User> Users => Set<User>();

    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();

    public DbSet<AuditLogEntry> AuditLog => Set<AuditLogEntry>();

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    public DbSet<InboxMessage> InboxMessages => Set<InboxMessage>();

    /// <summary>Value for the <c>app.tenant_id</c> session setting used by RLS policies.</summary>
    internal string TenantSessionValue =>
        _tenant.IsSystem ? SystemTenantSessionValue
        : _tenant.HasTenant ? _tenant.TenantId.ToString("D")
        : string.Empty;

    // Referenced from query filters; EF Core evaluates these per context instance.
    private bool IsSystemScope => _tenant.IsSystem;

    private Guid CurrentTenantId => _tenant.TenantId;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PayRailDbContext).Assembly);

        modelBuilder.Entity<FundingAccount>().HasQueryFilter(e => IsSystemScope || e.TenantId == CurrentTenantId);
        modelBuilder.Entity<PayoutBatch>().HasQueryFilter(e => IsSystemScope || e.TenantId == CurrentTenantId);
        modelBuilder.Entity<PayoutItem>().HasQueryFilter(e => IsSystemScope || e.TenantId == CurrentTenantId);
        modelBuilder.Entity<BulkImportChunk>().HasQueryFilter(e => IsSystemScope || e.TenantId == CurrentTenantId);
        modelBuilder.Entity<LedgerEntry>().HasQueryFilter(e => IsSystemScope || e.TenantId == CurrentTenantId);
        modelBuilder.Entity<PayoutBatchStatusChange>().HasQueryFilter(e => IsSystemScope || e.TenantId == CurrentTenantId);
        modelBuilder.Entity<User>().HasQueryFilter(e => IsSystemScope || e.TenantId == CurrentTenantId);
        modelBuilder.Entity<ApiKey>().HasQueryFilter(e => IsSystemScope || e.TenantId == CurrentTenantId);
        modelBuilder.Entity<AuditLogEntry>().HasQueryFilter(e => IsSystemScope || e.TenantId == CurrentTenantId);
    }
}
