namespace PayRail.Application.Abstractions.Handlers;

/// <summary>Explicit command handler (no MediatR). Registered one by one in DI.</summary>
public interface ICommandHandler<in TCommand, TResult>
{
    Task<TResult> HandleAsync(TCommand command, CancellationToken cancellationToken);
}
