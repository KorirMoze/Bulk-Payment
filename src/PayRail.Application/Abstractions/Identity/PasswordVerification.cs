namespace PayRail.Application.Abstractions.Identity;

public enum PasswordVerification
{
    Failed,
    Success,

    /// <summary>Correct, but hashed with weaker parameters than today's: store a fresh hash.</summary>
    SuccessRehashNeeded,
}
