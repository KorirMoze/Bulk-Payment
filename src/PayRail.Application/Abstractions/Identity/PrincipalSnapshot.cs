using PayRail.Domain.Enums;

namespace PayRail.Application.Abstractions.Identity;

/// <summary>What the edge needs to know about a caller: tenant, user and current roles.</summary>
public sealed record PrincipalSnapshot(Guid TenantId, Guid UserId, string Name, IReadOnlySet<UserRole> Roles);
