using Microsoft.Extensions.Logging;

namespace PayRail.Infrastructure.Providers;

public sealed class MobileMoneyAdapter(HttpClient httpClient, ILogger<MobileMoneyAdapter> logger) : HttpPayoutProviderAdapter(httpClient, logger)
{
    public const string Code = "mobile-money";

    public override string ProviderCode => Code;
}
