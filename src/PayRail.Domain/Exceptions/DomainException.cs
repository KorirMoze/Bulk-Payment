namespace PayRail.Domain.Exceptions;

/// <summary>Raised when a business rule or invariant is violated. Mapped to HTTP 422 at the edge.</summary>
public sealed class DomainException : Exception
{
    public DomainException(string message)
        : base(message)
    {
    }

    public DomainException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public DomainException()
    {
    }
}
