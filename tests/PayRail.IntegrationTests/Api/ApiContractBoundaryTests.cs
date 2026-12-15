using System.Reflection;
using PayRail.Api.Contracts.PayoutBatches;

namespace PayRail.IntegrationTests.Api;

/// <summary>
/// The HTTP contract (<c>PayRail.Api.Contracts.*</c>) is its own boundary: public request/response DTOs must not
/// expose Domain or Application types, so internal refactors cannot silently change the public API.
/// </summary>
public sealed class ApiContractBoundaryTests
{
    private static readonly Assembly ApiAssembly = typeof(PayoutBatchAcceptedResponse).Assembly;

    private static IEnumerable<Type> ContractDtos() => ApiAssembly.GetTypes()
        .Where(t => t is { IsPublic: true, Namespace: not null } && t.Namespace.StartsWith("PayRail.Api.Contracts", StringComparison.Ordinal));

    [Fact]
    public void Contract_dtos_exist()
    {
        Assert.NotEmpty(ContractDtos());
    }

    [Fact]
    public void Contract_dtos_do_not_expose_domain_or_application_types()
    {
        var leaks = (
            from dto in ContractDtos()
            from property in dto.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            from type in Flatten(property.PropertyType)
            where IsInternalLayer(type)
            select $"{dto.Name}.{property.Name}: {type.FullName}").ToList();

        Assert.Empty(leaks);
    }

    private static bool IsInternalLayer(Type type) =>
        type.Namespace is { } ns
        && (ns.StartsWith("PayRail.Domain", StringComparison.Ordinal)
            || ns.StartsWith("PayRail.Application", StringComparison.Ordinal)
            || ns.StartsWith("PayRail.Infrastructure", StringComparison.Ordinal));

    private static IEnumerable<Type> Flatten(Type type)
    {
        yield return type;
        var element = type.IsArray ? type.GetElementType() : null;
        foreach (var inner in (element is null ? [] : new[] { element }).Concat(type.IsGenericType ? type.GetGenericArguments() : []))
        {
            foreach (var nested in Flatten(inner))
            {
                yield return nested;
            }
        }
    }
}
