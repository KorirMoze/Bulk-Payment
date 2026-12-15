using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using PayRail.Application.Abstractions.Providers;

namespace PayRail.Infrastructure.Providers;

public sealed class ChaosMockProviderOptions
{
    public const string SectionName = "Providers:ChaosMock";

    /// <summary>Relative weights of each outcome. Unknown outcomes are "secretly" paid or not (see <see cref="UnknownPaidRatio"/>).</summary>
    public double SettledWeight { get; set; } = 0.80;

    public double AcceptedWeight { get; set; } = 0.10;

    public double RejectedWeight { get; set; } = 0.05;

    public double UnknownWeight { get; set; } = 0.05;

    /// <summary>Share of Unknown outcomes that were actually paid (what reconciliation later discovers).</summary>
    public double UnknownPaidRatio { get; set; } = 0.5;

    public TimeSpan MinLatency { get; set; } = TimeSpan.Zero;

    public TimeSpan MaxLatency { get; set; } = TimeSpan.FromMilliseconds(20);

    /// <summary>How long an Accepted payout stays Pending before GetStatus reports it settled.</summary>
    public TimeSpan AcceptedSettlesAfter { get; set; } = TimeSpan.FromSeconds(5);

    public int? Seed { get; set; }
}

/// <summary>
/// Configurable fake rail for local and test runs. It honours the idempotency key exactly like a real provider:
/// a repeated <see cref="DisburseAsync"/> for the same payout returns the original outcome and never pays twice.
/// </summary>
public sealed class ChaosMockProvider(IOptions<ChaosMockProviderOptions> options, TimeProvider timeProvider) : IPayoutProviderAdapter
{
    public const string Code = "chaos-mock";

    private readonly ConcurrentDictionary<Guid, Record> _payouts = new();
    private readonly Random _random = options.Value.Seed is { } seed ? new Random(seed) : Random.Shared;
    private readonly Lock _randomLock = new();

    public string ProviderCode => Code;

    /// <summary>Number of distinct payouts actually executed (for tests: must never exceed one per item).</summary>
    public int ExecutedPayouts => _payouts.Values.Count(r => r.Paid);

    public int Calls => _calls;

    private int _calls;

    public async Task<DisbursementResult> DisburseAsync(DisbursementRequest request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _calls);
        await Task.Delay(NextLatency(), timeProvider, cancellationToken);

        var record = _payouts.GetOrAdd(request.PayoutItemId, _ => NewRecord(request));
        return record.Result;
    }

    public Task<ProviderStatusResult> GetStatusAsync(Guid payoutItemId, CancellationToken cancellationToken)
    {
        if (!_payouts.TryGetValue(payoutItemId, out var record))
        {
            return Task.FromResult(new ProviderStatusResult(ProviderPayoutState.NotFound, null, null, null));
        }

        var status = record.Result.Outcome switch
        {
            DisbursementOutcome.TerminalRejection => new ProviderStatusResult(ProviderPayoutState.Failed, null, record.Result.FailureCode, record.Result.FailureReason),
            DisbursementOutcome.Accepted when timeProvider.GetUtcNow() - record.CreatedOn < options.Value.AcceptedSettlesAfter =>
                new ProviderStatusResult(ProviderPayoutState.Pending, record.Reference, null, null),
            _ when record.Paid => new ProviderStatusResult(ProviderPayoutState.Succeeded, record.Reference, null, null),
            _ => new ProviderStatusResult(ProviderPayoutState.Failed, null, "PROVIDER_NOT_EXECUTED", "The provider never executed the payout."),
        };
        return Task.FromResult(status);
    }

    /// <summary>Forces the outcome for a specific payout (tests).</summary>
    public void Script(Guid payoutItemId, DisbursementResult result, bool paid) =>
        _payouts[payoutItemId] = new Record(result, paid, result.ProviderReference ?? $"CHAOS-{payoutItemId:N}"[..20], timeProvider.GetUtcNow());

    private Record NewRecord(DisbursementRequest request)
    {
        var o = options.Value;
        var total = o.SettledWeight + o.AcceptedWeight + o.RejectedWeight + o.UnknownWeight;
        double roll, paidRoll;
        lock (_randomLock)
        {
            roll = _random.NextDouble() * total;
            paidRoll = _random.NextDouble();
        }

        var reference = $"CHAOS-{request.PayoutItemId:N}"[..20];
        var now = timeProvider.GetUtcNow();
        if ((roll -= o.SettledWeight) < 0)
        {
            return new Record(DisbursementResult.Settled(reference), true, reference, now);
        }

        if ((roll -= o.AcceptedWeight) < 0)
        {
            return new Record(DisbursementResult.Accepted(reference), true, reference, now);
        }

        if ((roll -= o.RejectedWeight) < 0)
        {
            return new Record(DisbursementResult.Rejected("INVALID_RECIPIENT", "Recipient is not registered for mobile money."), false, reference, now);
        }

        return new Record(DisbursementResult.Unknown("Simulated timeout after the request was sent."), paidRoll < o.UnknownPaidRatio, reference, now);
    }

    private TimeSpan NextLatency()
    {
        var o = options.Value;
        if (o.MaxLatency <= o.MinLatency)
        {
            return o.MinLatency;
        }

        lock (_randomLock)
        {
            return o.MinLatency + TimeSpan.FromTicks((long)(_random.NextDouble() * (o.MaxLatency - o.MinLatency).Ticks));
        }
    }

    private sealed record Record(DisbursementResult Result, bool Paid, string Reference, DateTimeOffset CreatedOn);
}
