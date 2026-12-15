using System.Collections.Frozen;
using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PayRail.Application.Abstractions.Messaging;
using PayRail.Application.Abstractions.Tenancy;
using PayRail.Application.Payouts;
using PayRail.Contracts;
using PayRail.Infrastructure.Observability;

namespace PayRail.Infrastructure.Messaging;

/// <summary>A consumer subscription: one queue/subscription per consumer, bound to one event type.</summary>
public sealed record ConsumerRegistration(string ConsumerName, string EventType, Type EventClrType);

/// <summary>
/// Broker-agnostic inbound pipeline: deserialize, open a DI scope, set the tenant from the event, push the
/// correlation id into the logging scope and the trace, then call the consumer. Throwing means "redeliver".
/// </summary>
public sealed class InboundMessageDispatcher(IServiceScopeFactory scopeFactory, ILogger<InboundMessageDispatcher> logger)
{
    public static readonly IReadOnlyList<ConsumerRegistration> Registrations =
    [
        new(PayoutDisbursementConsumer.ConsumerName, nameof(PayoutItemRequestedEvent), typeof(PayoutItemRequestedEvent)),
        new(PayoutSettlementConsumer.ConsumerName, nameof(PayoutItemSucceededEvent), typeof(PayoutItemSucceededEvent)),
        new(PayoutCompensationConsumer.ConsumerName, nameof(PayoutItemFailedEvent), typeof(PayoutItemFailedEvent)),
    ];

    private static readonly FrozenDictionary<Type, Func<IServiceProvider, IIntegrationEvent, CancellationToken, Task>> Invokers =
        new Dictionary<Type, Func<IServiceProvider, IIntegrationEvent, CancellationToken, Task>>
        {
            [typeof(PayoutItemRequestedEvent)] = Invoke<PayoutItemRequestedEvent>,
            [typeof(PayoutItemSucceededEvent)] = Invoke<PayoutItemSucceededEvent>,
            [typeof(PayoutItemFailedEvent)] = Invoke<PayoutItemFailedEvent>,
        }.ToFrozenDictionary();

    public async Task DispatchAsync(ConsumerRegistration registration, ReadOnlyMemory<byte> body, string? traceParent, CancellationToken cancellationToken)
    {
        var integrationEvent = IntegrationEventSerializer.Deserialize(registration.EventType, body.Span);
        if (integrationEvent is not ITenantScopedEvent tenantEvent)
        {
            throw new InvalidOperationException($"Event {registration.EventType} carries no tenant.");
        }

        ActivityContext.TryParse(traceParent, null, out var parent);
        using var activity = PayRailTelemetry.ActivitySource.StartActivity($"consume {registration.EventType}", ActivityKind.Consumer, parent);
        activity?.SetTag("messaging.consumer", registration.ConsumerName);
        activity?.SetTag("payrail.event_id", integrationEvent.EventId);
        activity?.SetTag("payrail.correlation_id", integrationEvent.CorrelationId);

        using var logScope = logger.BeginScope(new Dictionary<string, object>
        {
            ["CorrelationId"] = integrationEvent.CorrelationId,
            ["EventId"] = integrationEvent.EventId,
            ["TenantId"] = tenantEvent.TenantId,
            ["Consumer"] = registration.ConsumerName,
        });

        await using var scope = scopeFactory.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SetTenant(tenantEvent.TenantId);
        try
        {
            await Invokers[registration.EventClrType](scope.ServiceProvider, integrationEvent, cancellationToken);
            PayRailTelemetry.MessagesConsumed.Add(1, new KeyValuePair<string, object?>("consumer", registration.ConsumerName), new KeyValuePair<string, object?>("outcome", "ack"));
        }
        catch (Exception ex)
        {
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            PayRailTelemetry.MessagesConsumed.Add(1, new KeyValuePair<string, object?>("consumer", registration.ConsumerName), new KeyValuePair<string, object?>("outcome", "retry"));
            logger.LogError(ex, "{Consumer} failed for event {EventId}; the broker will redeliver", registration.ConsumerName, integrationEvent.EventId);
            throw;
        }
    }

    private static Task Invoke<TEvent>(IServiceProvider services, IIntegrationEvent integrationEvent, CancellationToken cancellationToken)
        where TEvent : ITenantScopedEvent =>
        services.GetRequiredService<IIntegrationEventConsumer<TEvent>>().ConsumeAsync((TEvent)integrationEvent, cancellationToken);
}
