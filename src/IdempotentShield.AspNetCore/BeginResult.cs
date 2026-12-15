using System.Text.Json.Serialization;
using StackExchange.Redis;

namespace IdempotentShield.AspNetCore;

public sealed record BeginResult(BeginOutcome Outcome, string? LockToken, StoredResponse? Response);
