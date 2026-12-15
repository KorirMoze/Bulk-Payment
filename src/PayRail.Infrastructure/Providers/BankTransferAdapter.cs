using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Polly.Timeout;
using PayRail.Application.Abstractions.Providers;
using PayRail.Application.Common;

namespace PayRail.Infrastructure.Providers;

public sealed class BankTransferAdapter(HttpClient httpClient, ILogger<BankTransferAdapter> logger) : HttpPayoutProviderAdapter(httpClient, logger)
{
    public const string Code = "bank-transfer";

    public override string ProviderCode => Code;
}
