using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace PayRail.Infrastructure.Observability;

/// <summary>Shared OpenTelemetry sources. Registered by the API host (<c>AddSource</c>/<c>AddMeter</c>).</summary>
public static class PayRailTelemetry
{
    public const string SourceName = "PayRail.BulkPayoutEngine";

    public static readonly ActivitySource ActivitySource = new(SourceName);

    public static readonly Meter Meter = new(SourceName);

    public static readonly Counter<long> OutboxPublished = Meter.CreateCounter<long>("payrail.outbox.published");

    public static readonly Counter<long> OutboxFailures = Meter.CreateCounter<long>("payrail.outbox.failures");

    public static readonly Counter<long> OutboxDeadLettered = Meter.CreateCounter<long>("payrail.outbox.dead_lettered");

    public static readonly Counter<long> MessagesConsumed = Meter.CreateCounter<long>("payrail.messages.consumed");

    public static readonly Counter<long> PayoutsReconciled = Meter.CreateCounter<long>("payrail.payouts.reconciled");

    public static readonly Counter<long> StuckPayoutAlerts = Meter.CreateCounter<long>("payrail.items.stuck_processing");

    public static readonly Counter<long> ProviderOutcomes = Meter.CreateCounter<long>("payrail.payouts.processed");
}
