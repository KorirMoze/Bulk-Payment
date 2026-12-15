using System.Text.Json.Serialization;
using StackExchange.Redis;

namespace IdempotentShield.AspNetCore;

public enum BeginOutcome
{
    Started,
    InProgress,
    Completed,
    FingerprintMismatch,
}
