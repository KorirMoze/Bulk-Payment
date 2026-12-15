namespace PayRail.Application.Abstractions.Messaging;

/// <summary>A serialized integration event leaving the outbox.</summary>
public sealed record OutboundMessage(
    Guid MessageId,
    string Type,
    string Payload,
    Guid CorrelationId,
    Guid? TenantId,
    DateTime OccurredOnUtc);
