namespace PayRail.Application.Abstractions.Providers;

public enum DisbursementOutcome
{
    /// <summary>Settlement confirmed synchronously.</summary>
    Settled,

    /// <summary>Accepted; the provider settles asynchronously and reports through a webhook.</summary>
    Accepted,

    /// <summary>Definitively rejected (e.g. invalid MSISDN). Safe to release funds.</summary>
    TerminalRejection,

    /// <summary>The request may or may not have been executed. Never release funds; reconcile.</summary>
    Unknown,
}
