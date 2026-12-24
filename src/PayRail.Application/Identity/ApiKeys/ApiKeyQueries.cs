using PayRail.Application.Abstractions.Handlers;
using PayRail.Application.Abstractions.Identity;
using PayRail.Application.Abstractions.Persistence;

namespace PayRail.Application.Identity.ApiKeys;

public sealed record ListApiKeysQuery;

public sealed class ListApiKeysHandler(IPermissionChecker permissions, IApiKeyRepository keys) : IQueryHandler<ListApiKeysQuery, IReadOnlyList<ApiKeyView>>
{
    public async Task<IReadOnlyList<ApiKeyView>> HandleAsync(ListApiKeysQuery query, CancellationToken cancellationToken)
    {
        permissions.Demand(Permission.ManageApiKeys);
        return (await keys.ListAsync(cancellationToken)).Select(k => ApiKeyView.From(k.Key, k.ServiceAccount)).ToList();
    }
}
