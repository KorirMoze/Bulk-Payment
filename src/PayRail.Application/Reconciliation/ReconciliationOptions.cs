namespace PayRail.Application.Reconciliation;

public sealed class ReconciliationOptions
{
    public const string SectionName = "Reconciliation";

    public bool Enabled { get; set; } = true;

    /// <summary>Items in Processing longer than this are checked with the provider.</summary>
    public TimeSpan StuckThreshold { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>
    /// TODO(decision): maximum time in Processing before manual review. Default (§10): 24 hours.
    /// Past this, an unresolved item raises an alert. It is never failed automatically.
    /// </summary>
    public TimeSpan MaxAge { get; set; } = TimeSpan.FromHours(24);

    public TimeSpan PollInterval { get; set; } = TimeSpan.FromMinutes(1);

    public int ItemsPerPoll { get; set; } = 200;
}
