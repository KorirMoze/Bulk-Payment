using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Polly.Timeout;
using PayRail.Application.Abstractions.Providers;
using PayRail.Application.Common;

namespace PayRail.Infrastructure.Providers;

public sealed class MobileMoneyAdapter(HttpClient httpClient, ILogger<MobileMoneyAdapter> logger) : HttpPayoutProviderAdapter(httpClient, logger)
{
    public const string Code = "mobile-money";

    public override string ProviderCode => Code;
}
