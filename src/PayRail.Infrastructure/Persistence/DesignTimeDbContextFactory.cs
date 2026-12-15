using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using PayRail.Application.Abstractions.Tenancy;

namespace PayRail.Infrastructure.Persistence;

/// <summary>Used only by <c>dotnet ef</c> to build the model for migrations.</summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<PayRailDbContext>
{
    public PayRailDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<PayRailDbContext>();
        PersistenceSetup.Configure(options, "Host=localhost;Database=payrail;Username=postgres;Password=postgres");
        var tenant = new TenantContext();
        tenant.UseSystemScope();
        return new PayRailDbContext(options.Options, tenant);
    }
}
