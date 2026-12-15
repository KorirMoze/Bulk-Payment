namespace PayRail.Application.Abstractions.Persistence;

/// <summary>
/// An optimistic-concurrency (<c>xmin</c>) conflict or serialization failure. Infrastructure translates
/// provider-specific errors into this so the Application layer never sees EF Core or Npgsql types.
/// </summary>
public sealed class ConcurrencyConflictException : Exception
{
    public ConcurrencyConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public ConcurrencyConflictException(string message)
        : base(message)
    {
    }

    public ConcurrencyConflictException()
    {
    }
}

/// <summary>A unique/primary-key violation (PostgreSQL SQLSTATE 23505).</summary>
public sealed class DuplicateKeyException : Exception
{
    public DuplicateKeyException(string? constraintName, Exception innerException)
        : base($"Duplicate key violates unique constraint '{constraintName}'.", innerException)
    {
        ConstraintName = constraintName;
    }

    public DuplicateKeyException(string message)
        : base(message)
    {
    }

    public DuplicateKeyException()
    {
    }

    public string? ConstraintName { get; }
}
