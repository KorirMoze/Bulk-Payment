using PayRail.Application.Abstractions.Audit;
using PayRail.Application.Abstractions.Factories;
using PayRail.Application.Abstractions.Handlers;
using PayRail.Application.Abstractions.Identity;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Application.Abstractions.Tenancy;
using PayRail.Domain.Enums;

namespace PayRail.Application.Identity.ApiKeys;

public sealed record CreateApiKeyCommand(string Name, IReadOnlyList<UserRole> Roles);

/// <summary>The new key. <see cref="Secret"/> is returned this once and never stored.</summary>
public sealed record CreatedApiKey(ApiKeyView Key, string Secret);

/// <summary>
/// Issues a key for a machine client, with its own service account holding the given roles.
/// TODO(decision): keys may not hold Approver or Admin, so approvals and user management always need a person.
/// </summary>
public sealed class CreateApiKeyHandler(
    ITenantContext tenant,
    ICurrentUser currentUser,
    IPermissionChecker permissions,
    IUserRepository users,
    IUserFactory userFactory,
    IApiKeyRepository keys,
    IApiKeyFactory keyFactory,
    IAuditTrail auditTrail,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : ICommandHandler<CreateApiKeyCommand, CreatedApiKey>
{
    public static readonly IReadOnlySet<UserRole> AllowedRoles = new HashSet<UserRole> { UserRole.Uploader, UserRole.Viewer, UserRole.Compliance };

    public const int PrefixLength = 12;

    public async Task<CreatedApiKey> HandleAsync(CreateApiKeyCommand command, CancellationToken cancellationToken)
    {
        permissions.Demand(Permission.ManageApiKeys);

        var errors = new Dictionary<string, string[]>();
        IdentityRules.ValidateName(command.Name, "name", errors);
        if (command.Roles is not { Count: > 0 } || command.Roles.Any(r => !AllowedRoles.Contains(r)))
        {
            errors["roles"] = [$"One or more of: {string.Join(", ", AllowedRoles.Order())}."];
        }

        IdentityRules.ThrowIfAny(errors);

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var name = command.Name.Trim();
        var secret = ApiKeyHash.Generate();
        var account = userFactory.CreateServiceAccount(tenant.TenantId, name, command.Roles, now);
        var key = keyFactory.Issue(account, name, ApiKeyHash.Compute(secret), secret[..PrefixLength], currentUser.UserId, now);
        users.Add(account);
        keys.Add(key);
        auditTrail.Record("api_key.created", "api_key", key.Id.ToString("D"), after: new { key.Name, key.KeyPrefix, Roles = account.Roles.Select(r => r.ToString()) });
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return new CreatedApiKey(ApiKeyView.From(key, account), secret);
    }
}
