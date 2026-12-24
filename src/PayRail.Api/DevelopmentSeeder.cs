using PayRail.Application.Abstractions.Factories;
using PayRail.Application.Abstractions.Identity;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Application.Identity;
using PayRail.Application.Tenancy;
using PayRail.Domain.Enums;
using PayRail.Domain.ValueObjects;

namespace PayRail.Api;

public sealed class DevSeedOptions
{
    public const string SectionName = "DevSeed";

    public bool Enabled { get; set; }

    public List<DevSeedAccount> Accounts { get; set; } = [];

    public List<DevSeedUser> Users { get; set; } = [];

    /// <summary>
    /// Password for every seeded user. A secret: set it with
    /// <c>dotnet user-secrets set "DevSeed:UserPassword" "..." --project src/PayRail.Api</c>. Without it no users are seeded.
    /// </summary>
    public string? UserPassword { get; set; }
}

public sealed class DevSeedUser
{
    public Guid TenantId { get; set; }

    public string Email { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    public List<UserRole> Roles { get; set; } = [];
}

public sealed class DevSeedAccount
{
    public Guid TenantId { get; set; }

    public Guid AccountId { get; set; }

    public decimal OpeningBalance { get; set; }

    public string Currency { get; set; } = "KES";
}

/// <summary>
/// Development only: opens funding accounts so a local run has float to disburse, and adds people to sign in as
/// (admin, uploader, two approvers). Top-ups are a Phase 2 feature (§11.4.4); production accounts and the first admin
/// are provisioned out of band.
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

        await SeedUsersAsync(services, options, logger);
    }

    private static async Task SeedUsersAsync(IServiceProvider services, DevSeedOptions options, ILogger logger)
    {
        if (options.Users.Count == 0)
        {
            return;
        }

        if (options.UserPassword is not { Length: >= IdentityRules.MinPasswordLength })
        {
            logger.LogWarning(
                "DevSeed:UserPassword is not set (or shorter than {Min} characters), so no users were seeded. Set it with dotnet user-secrets",
                IdentityRules.MinPasswordLength);
            return;
        }

        var hash = services.GetRequiredService<IPasswordHasher>().Hash(options.UserPassword);
        foreach (var seed in options.Users)
        {
            await using var scope = services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantContext>().SetTenant(seed.TenantId);
            var users = scope.ServiceProvider.GetRequiredService<IUserRepository>();
            var email = IdentityRules.NormalizeEmail(seed.Email);
            if (await users.FindByEmailAsync(email, CancellationToken.None) is not null)
            {
                continue;
            }

            var factory = scope.ServiceProvider.GetRequiredService<IUserFactory>();
            users.Add(factory.CreatePerson(seed.TenantId, email, seed.DisplayName, seed.Roles, hash, services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime));
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(CancellationToken.None);
            logger.LogInformation("Seeded user {Email} with roles {Roles}", email, string.Join(", ", seed.Roles));
        }
    }
}
