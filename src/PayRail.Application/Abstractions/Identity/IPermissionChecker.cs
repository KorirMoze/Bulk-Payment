using PayRail.Application.Identity;

namespace PayRail.Application.Abstractions.Identity;

/// <summary>
/// Handlers call this before doing anything (§11.6.2: permissions are checked in handlers, not only on endpoints).
/// Named to avoid confusion with ASP.NET Core's <c>IAuthorizationService</c>.
/// </summary>
public interface IPermissionChecker
{
    bool Has(Permission permission);

    /// <summary>Throws <c>ForbiddenException</c> (403) when the current user lacks <paramref name="permission"/>.</summary>
    void Demand(Permission permission);
}
