using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PayRail.Api.Contracts.Identity;
using PayRail.Api.Hosting;
using PayRail.Application.Abstractions.Handlers;
using PayRail.Application.Identity;
using PayRail.Application.Identity.Users;

namespace PayRail.Api.Controllers;

/// <summary>
/// Sign-in and the caller's own account. Sign-in is the only <c>/api</c> route that needs no credentials; it is
/// rate-limited per IP, and the account locks after five wrong passwords.
/// </summary>
[ApiController]
[Route("api/v1")]
[Tags("Auth")]
[Produces("application/json")]
public sealed class AuthController(
    ICommandHandler<SignInCommand, SignedIn> signInHandler,
    ICommandHandler<ChangePasswordCommand, UserView> changePasswordHandler,
    IQueryHandler<GetCurrentUserQuery, CurrentUserView> currentUserHandler) : ControllerBase
{
    /// <summary>Exchange email and password for a bearer token.</summary>
    [HttpPost("auth/login")]
    [EnableRateLimiting(ServiceCollectionExtensions.SignInRateLimitPolicy)]
    [Consumes("application/json")]
    [ProducesResponseType<SignInResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<SignInResponse> SignIn(SignInRequest request, CancellationToken cancellationToken) =>
        (await signInHandler.HandleAsync(request.ToCommand(), cancellationToken)).ToResponse();

    /// <summary>Who the caller is, their roles, and what those roles allow.</summary>
    [HttpGet("me")]
    [ProducesResponseType<CurrentUserResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    public async Task<CurrentUserResponse> Me(CancellationToken cancellationToken) =>
        (await currentUserHandler.HandleAsync(new GetCurrentUserQuery(), cancellationToken)).ToResponse();

    /// <summary>Change your own password. The current password is required.</summary>
    [HttpPost("me/password")]
    [Consumes("application/json")]
    [ProducesResponseType<UserResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    public async Task<UserResponse> ChangePassword(ChangePasswordRequest request, CancellationToken cancellationToken) =>
        (await changePasswordHandler.HandleAsync(request.ToCommand(), cancellationToken)).ToResponse();
}
