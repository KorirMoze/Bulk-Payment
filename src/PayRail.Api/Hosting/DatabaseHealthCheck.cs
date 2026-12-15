using Microsoft.Extensions.Diagnostics.HealthChecks;
using PayRail.Infrastructure.Persistence;

namespace PayRail.Api.Hosting;

internal sealed class DatabaseHealthCheck(PayRailDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        await db.Database.CanConnectAsync(cancellationToken) ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy("PostgreSQL unreachable");
}
