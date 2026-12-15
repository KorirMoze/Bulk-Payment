using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace PayRail.Infrastructure.Messaging.AzureServiceBus;

internal sealed class ServiceBusClientProvider(IOptions<MessagingOptions> options) : IAsyncDisposable
{
    private readonly Lazy<ServiceBusClient> _client = new(() => new ServiceBusClient(
        options.Value.AzureServiceBus.ConnectionString
            ?? throw new InvalidOperationException("Messaging:AzureServiceBus:ConnectionString is not configured.")));

    public ServiceBusClient Client => _client.Value;

    public AzureServiceBusOptions Options => options.Value.AzureServiceBus;

    public async ValueTask DisposeAsync()
    {
        if (_client.IsValueCreated)
        {
            await _client.Value.DisposeAsync();
        }
    }
}
