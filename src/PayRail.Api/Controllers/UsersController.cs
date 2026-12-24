using Microsoft.AspNetCore.Mvc;
using PayRail.Api.Contracts.Identity;
using PayRail.Application.Abstractions.Handlers;
using PayRail.Application.Identity.Users;

namespace PayRail.Api.Controllers;

/// <summary>People in the tenant. Admin only (ManageUsers); every change is written to the audit log.</summary>
[ApiController]
[Route("api/v1/users")]
[Tags("Users")]
[Produces("application/json")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
public sealed class UsersController(
    IQueryHandler<ListUsersQuery, IReadOnlyList<UserView>> listHandler,
    ICommandHandler<CreateUserCommand, UserView> createHandler,
    ICommandHandler<UpdateUserRolesCommand, UserView> rolesHandler,
    ICommandHandler<SetUserActiveCommand, UserView> activeHandler) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<UserResponse>>(StatusCodes.Status200OK)]
    public async Task<IReadOnlyList<UserResponse>> List(CancellationToken cancellationToken) =>
        (await listHandler.HandleAsync(new ListUsersQuery(), cancellationToken)).ToResponse();

    /// <summary>Add a person with an initial password (12+ characters) to hand over out of band.</summary>
    [HttpPost]
    [Consumes("application/json")]
    [ProducesResponseType<UserResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult<UserResponse>> Create(CreateUserRequest request, CancellationToken cancellationToken)
    {
        var user = (await createHandler.HandleAsync(request.ToCommand(), cancellationToken)).ToResponse();
        return Created($"/api/v1/users/{user.Id}", user);
    }

    /// <summary>Replace a person's roles.</summary>
    [HttpPut("{userId:guid}/roles")]
    [Consumes("application/json")]
    [ProducesResponseType<UserResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<UserResponse> UpdateRoles(Guid userId, UpdateUserRolesRequest request, CancellationToken cancellationToken) =>
        (await rolesHandler.HandleAsync(request.ToCommand(userId), cancellationToken)).ToResponse();

    /// <summary>Stop a person signing in. Their current token stops working too.</summary>
    [HttpPost("{userId:guid}/deactivate")]
    [ProducesResponseType<UserResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<UserResponse> Deactivate(Guid userId, CancellationToken cancellationToken) =>
        (await activeHandler.HandleAsync(new SetUserActiveCommand(userId, Active: false), cancellationToken)).ToResponse();

    /// <summary>Let a deactivated person sign in again; also clears a lockout.</summary>
    [HttpPost("{userId:guid}/reactivate")]
    [ProducesResponseType<UserResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<UserResponse> Reactivate(Guid userId, CancellationToken cancellationToken) =>
        (await activeHandler.HandleAsync(new SetUserActiveCommand(userId, Active: true), cancellationToken)).ToResponse();
}
