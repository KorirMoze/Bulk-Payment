namespace PayRail.Application.Payouts;

/// <summary>
/// Contradictory outcomes for one payout (e.g. success reported after funds were already released).
/// Never resolved automatically: the message is redelivered until it is dead-lettered for manual review.
/// </summary>
public sealed class PayoutStateConflictException : Exception
{
    public PayoutStateConflictException(string message)
        : base(message)
    {
    }

    public PayoutStateConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public PayoutStateConflictException()
    {
    }
}
