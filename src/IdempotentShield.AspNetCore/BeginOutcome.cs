namespace IdempotentShield.AspNetCore;

public enum BeginOutcome
{
    Started,
    InProgress,
    Completed,
    FingerprintMismatch,
}
