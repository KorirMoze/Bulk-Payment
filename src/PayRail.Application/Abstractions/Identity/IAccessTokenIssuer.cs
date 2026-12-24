using PayRail.Domain.Entities;

namespace PayRail.Application.Abstractions.Identity;

/// <summary>Issues the short-lived bearer token a signed-in user sends. Implemented in PayRail.Api (JWT).</summary>
public interface IAccessTokenIssuer
{
    AccessToken Issue(User user);
}
