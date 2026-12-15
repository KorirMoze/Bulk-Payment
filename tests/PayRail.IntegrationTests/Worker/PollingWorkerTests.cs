using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using PayRail.Worker.Services;
using PayRail.Worker.Workers;

namespace PayRail.IntegrationTests.Worker;

/// <summary>The "when" half of every polling job: runs on schedule, survives failures, respects the off switch.</summary>
public sealed class PollingWorkerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class CountingService(int failFirst = 0) : IWorkerService
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public Task RunOnceAsync(CancellationToken cancellationToken) =>
            Interlocked.Increment(ref _calls) <= failFirst
                ? throw new InvalidOperationException("simulated failure")
                : Task.CompletedTask;
    }

    private sealed class TestWorker(CountingService service, TimeProvider time, bool enabled)
        : PollingWorker<CountingService>(service, time, NullLogger.Instance)
    {
        protected override bool Enabled => enabled;

        protected override TimeSpan PollInterval => TimeSpan.FromSeconds(10);
    }

    private static async Task WaitForCallsAsync(CountingService service, int expected)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (service.Calls < expected && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10, Ct);
        }
    }

    [Fact]
    public async Task Runs_once_at_startup_then_on_every_tick()
    {
        var time = new FakeTimeProvider();
        var service = new CountingService();
        using var worker = new TestWorker(service, time, enabled: true);

        await worker.StartAsync(Ct);
        await WaitForCallsAsync(service, 1);
        Assert.Equal(1, service.Calls);

        time.Advance(TimeSpan.FromSeconds(10));
        await WaitForCallsAsync(service, 2);
        time.Advance(TimeSpan.FromSeconds(10));
        await WaitForCallsAsync(service, 3);
        Assert.Equal(3, service.Calls);

        await worker.StopAsync(Ct);
    }

    [Fact]
    public async Task A_failed_pass_is_retried_on_the_next_tick_instead_of_stopping_the_worker()
    {
        var time = new FakeTimeProvider();
        var service = new CountingService(failFirst: 2);
        using var worker = new TestWorker(service, time, enabled: true);

        await worker.StartAsync(Ct);
        await WaitForCallsAsync(service, 1);
        time.Advance(TimeSpan.FromSeconds(10));
        await WaitForCallsAsync(service, 2);
        time.Advance(TimeSpan.FromSeconds(10));
        await WaitForCallsAsync(service, 3);

        Assert.Equal(3, service.Calls);
        Assert.False(worker.ExecuteTask!.IsCompleted);
        await worker.StopAsync(Ct);
    }

    [Fact]
    public async Task A_disabled_worker_never_runs_its_service()
    {
        var time = new FakeTimeProvider();
        var service = new CountingService();
        using var worker = new TestWorker(service, time, enabled: false);

        await worker.StartAsync(Ct);
        time.Advance(TimeSpan.FromMinutes(5));
        await Task.Delay(100, Ct);

        Assert.Equal(0, service.Calls);
        Assert.True(worker.ExecuteTask!.IsCompleted);
        await worker.StopAsync(Ct);
    }
}
