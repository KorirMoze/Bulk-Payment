using System.Text.Json.Serialization;
using StackExchange.Redis;

namespace IdempotentShield.AspNetCore;

public sealed record StoredResponse(int StatusCode, string? ContentType, string? Location, string? BodyBase64);
