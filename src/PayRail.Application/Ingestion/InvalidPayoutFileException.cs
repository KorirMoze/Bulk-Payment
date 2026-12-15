namespace PayRail.Application.Ingestion;

/// <summary>The file as a whole cannot be read (missing header columns, runaway quoted field).</summary>
public sealed class InvalidPayoutFileException : Exception
{
    public InvalidPayoutFileException(string message)
        : base(message)
    {
    }

    public InvalidPayoutFileException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public InvalidPayoutFileException()
    {
    }
}
