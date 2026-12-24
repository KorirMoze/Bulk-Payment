using PayRail.Domain.Entities;

namespace PayRail.Application.Abstractions.Factories;

/// <summary>Creates API keys. Implemented by <c>ApiKeyFactory</c> in PayRail.Infrastructure.</summary>
public interface IApiKeyFactory
{
    ApiKey Issue(User serviceAccount, string name, string keySha256, string keyPrefix, Guid? createdByUserId, DateTime createdOnUtc);
}
