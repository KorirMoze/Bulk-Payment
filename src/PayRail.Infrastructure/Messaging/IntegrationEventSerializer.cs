using System.Collections.Frozen;
using System.Text.Json;
using PayRail.Contracts;

namespace PayRail.Infrastructure.Messaging;

/// <summary>
/// Maps integration event CLR types to stable wire names (the class name) and serializes payloads.
/// The wire name doubles as the broker routing key.
/// </summary>
public static class IntegrationEventSerializer
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private static readonly FrozenDictionary<string, Type> TypesByName = new[]
    {
        typeof(PayoutItemRequestedEvent),
        typeof(PayoutItemSucceededEvent),
        typeof(PayoutItemFailedEvent),
    }.ToFrozenDictionary(t => t.Name, StringComparer.Ordinal);

    public static string GetTypeName(Type eventType) =>
        TypesByName.ContainsKey(eventType.Name)
            ? eventType.Name
            : throw new InvalidOperationException($"Integration event type {eventType.FullName} is not registered.");

    public static string GetTypeName<TEvent>()
        where TEvent : IIntegrationEvent => GetTypeName(typeof(TEvent));

    public static string Serialize(IIntegrationEvent integrationEvent) =>
        JsonSerializer.Serialize(integrationEvent, integrationEvent.GetType(), JsonOptions);

    public static IIntegrationEvent Deserialize(string typeName, ReadOnlySpan<byte> payload)
    {
        if (!TypesByName.TryGetValue(typeName, out var type))
        {
            throw new InvalidOperationException($"Unknown integration event type '{typeName}'.");
        }

        return (IIntegrationEvent)(JsonSerializer.Deserialize(payload, type, JsonOptions)
            ?? throw new InvalidOperationException($"Payload for '{typeName}' deserialized to null."));
    }
}
