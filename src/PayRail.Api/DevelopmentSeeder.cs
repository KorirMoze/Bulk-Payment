using PayRail.Application.Abstractions.Factories;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Application.Tenancy;
using PayRail.Domain.ValueObjects;

namespace PayRail.Api;

public sealed class DevSeedOptions
{
    public const string SectionName = "DevSeed";

    public bool Enabled { get; set; }

    public List<DevSeedAccount> Accounts { get; set; } = [];
}

public sealed class DevSeedAccount
{
    public Guid TenantId { get; set; }

    public Guid AccountId { get; set; }

    public decimal OpeningBalance { get; set; }

    public string Currency { get; set; } = "KES";
}

/// <summary>
/// Development only: opens funding accounts so a local run has float to disburse.
/// Top-ups are a Phase 2 feature (§11.4.4); production accounts are provisioned out of band.
/// </summary>
internal static class DevelopmentSeeder
{
    public static async Task SeedAsync(IServiceProvider services, IConfiguration configuration, ILogger logger)
    {
        var options = configuration.GetSection(DevSeedOptions.SectionName).Get<DevSeedOptions>();
        if (options is not { Enabled: true })
        {
            return;
        }

        foreach (var seed in options.Accounts)
        {
            await using var scope = services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantContext>().SetTenant(seed.TenantId);
            var accounts = scope.ServiceProvider.GetRequiredService<IFundingAccountRepository>();
            if (await accounts.GetAsync(seed.AccountId, CancellationToken.None) is not null)
            {
                continue;
            }

            var accountFactory = scope.ServiceProvider.GetRequiredService<IFundingAccountFactory>();
            accounts.Add(accountFactory.Open(seed.AccountId, seed.TenantId, new Money(seed.OpeningBalance, seed.Currency)));
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(CancellationToken.None);
            logger.LogInformation("Seeded funding account {AccountId} for tenant {TenantId}", seed.AccountId, seed.TenantId);
        }
    }
}
