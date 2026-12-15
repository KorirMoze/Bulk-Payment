namespace PayRail.Domain.Payouts;

/// <summary>Well-known payout failure codes.</summary>
public static class FailureCodes
{
    /// <summary>Malformed CSV row; created directly as Failed, no funds reserved (§5.1).</summary>
    public const string InvalidRow = "INVALID_ROW";

    /// <summary>Not enough available balance when the row was ingested (open decision §10).</summary>
    public const string InsufficientFunds = "INSUFFICIENT_FUNDS";

    /// <summary>An earlier row in the same batch already used this external reference.</summary>
    public const string DuplicateExternalReference = "DUPLICATE_EXTERNAL_REFERENCE";

    public const string InvalidRecipient = "INVALID_RECIPIENT";

    public const string ProviderRejected = "PROVIDER_REJECTED";
}
