using Microsoft.Extensions.Logging;

namespace PayRail.Infrastructure.Providers;

public sealed class BankTransferAdapter(HttpClient httpClient, ILogger<BankTransferAdapter> logger) : HttpPayoutProviderAdapter(httpClient, logger)
{
    public const string Code = "bank-transfer";

    public override string ProviderCode => Code;
}
