using PayRail.Application.Abstractions.Audit;
using PayRail.Application.Abstractions.Handlers;
using PayRail.Application.Abstractions.Identity;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Application.Common;
using PayRail.Domain.Services;

namespace PayRail.Application.Identity.ApiKeys;

public sealed record RevokeApiKeyCommand(Guid ApiKeyId);

/// <summary>Revokes a key for good and deactivates its service account.</summary>
public sealed class RevokeApiKeyHandler(
    IPermissionChecker permissions,
    IApiKeyRepository keys,
    IUserRepository users,
    IPrincipalLookup principals,
    IAuditTrail auditTrail,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : ICommandHandler<RevokeApiKeyCommand, ApiKeyView>
{
    public async Task<ApiKeyView> HandleAsync(RevokeApiKeyCommand command, CancellationToken cancellationToken)
    {
        permissions.Demand(Permission.ManageApiKeys);
        var key = await keys.GetAsync(command.ApiKeyId, cancellationToken) ?? throw new NotFoundException("API key", command.ApiKeyId);
        var account = await users.GetAsync(key.UserId, cancellationToken) ?? throw new NotFoundException("API key", command.ApiKeyId);

        ApiKeyStateService.Revoke(key, timeProvider.GetUtcNow().UtcDateTime);
        if (account.Active)
        {
            UserStateService.Deactivate(account);
        }

        auditTrail.Record("api_key.revoked", "api_key", key.Id.ToString("D"), after: new { key.Name, key.KeyPrefix });
        await unitOfWork.SaveChangesAsync(cancellationToken);
        principals.InvalidateApiKey(key.KeySha256);
        principals.InvalidateUser(account.Id);
        return ApiKeyView.From(key, account);
    }
}
