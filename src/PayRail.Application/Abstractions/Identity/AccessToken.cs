namespace PayRail.Application.Abstractions.Identity;

public sealed record AccessToken(string Token, DateTime ExpiresOnUtc);
