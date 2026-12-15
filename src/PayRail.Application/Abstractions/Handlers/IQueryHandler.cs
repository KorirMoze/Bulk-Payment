namespace PayRail.Application.Abstractions.Handlers;

/// <summary>Explicit query handler (no MediatR). Registered one by one in DI.</summary>
public interface IQueryHandler<in TQuery, TResult>
{
    Task<TResult> HandleAsync(TQuery query, CancellationToken cancellationToken);
}
