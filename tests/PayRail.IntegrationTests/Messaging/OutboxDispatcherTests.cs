using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using PayRail.Application.Abstractions.Messaging;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Contracts;
using PayRail.Infrastructure.Messaging;
using PayRail.Infrastructure.Persistence.Outbox;
using PayRail.IntegrationTests.Infrastructure;

namespace PayRail.IntegrationTests.Messaging;

public sealed class OutboxDispatcherTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class RecordingPublisher : IMessageBrokerPublisher
    {
        public ConcurrentBag<Guid> Published { get; } = [];

        public Func<OutboundMessage, Exception?> Fail { get; set; } = _ => null;

        public async Task PublishAsync(OutboundMessage message, CancellationToken cancellationToken)
        {
            await Task.Delay(Random.Shared.Next(0, 3), cancellationToken);
            if (Fail(message) is { } ex)
            {
                throw ex;
            }

            Published.Add(message.MessageId);
        }
    }

    private async Task<(ServiceProvider Services, RecordingPublisher Publisher, string Db)> SetupAsync(int batchSize = 50)
    {
        var db = await postgres.CreateIsolatedDatabaseAsync();
        var publisher = new RecordingPublisher();
        var services = postgres.BuildServices(
            s =>
            {
                s.AddSingleton<IMessageBrokerPublisher>(publisher);
                s.Configure<OutboxOptions>(o => o.BatchSize = batchSize);
                s.AddScoped<OutboxDispatcher>();
            },
            db);
        return (services, publisher, db);
    }

    private static async Task<List<Guid>> StageAsync(IServiceProvider services, int count)
    {
        var tenantId = Guid.NewGuid();
        var ids = new List<Guid>();
        await using var scope = services.CreateTenantScope(tenantId);
        var outbox = scope.ServiceProvider.GetRequiredService<IOutbox>();
        for (var i = 0; i < count; i++)
        {
            var e = new PayoutItemSucceededEvent(Guid.NewGuid(), Guid.NewGuid(), DateTime.UtcNow.AddTicks(i), tenantId, Guid.NewGuid(), $"REF-{i}");
            outbox.Add(e);
            ids.Add(e.EventId);
        }

        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        return ids;
    }

    private static async Task<int> DispatchOnceAsync(IServiceProvider services)
    {
        await using var scope = services.CreateSystemScope();
        return await scope.ServiceProvider.GetRequiredService<OutboxDispatcher>().DispatchBatchAsync(Ct);
    }

    [Fact]
    public async Task Concurrent_dispatchers_never_publish_a_row_twice()
    {
        var (services, publisher, db) = await SetupAsync(batchSize: 10);
        await using var _ = services;
        var ids = await StageAsync(services, 300);

        await Task.WhenAll(Enumerable.Range(0, 6).Select(async _ =>
        {
            while (await DispatchOnceAsync(services) > 0)
            {
            }
        }));

        Assert.Equal(300, publisher.Published.Count);
        Assert.Equal(ids.Order(), publisher.Published.Order());
        Assert.Equal(0L, await postgres.ScalarAsync<long>("SELECT count(*) FROM outbox_messages WHERE processed_on_utc IS NULL", db));
    }

    [Fact]
    public async Task Failed_publish_increments_retry_and_truncates_last_error()
    {
        var (services, publisher, db) = await SetupAsync();
        await using var _ = services;
        var id = (await StageAsync(services, 1))[0];
        publisher.Fail = _ => new InvalidOperationException(new string('x', 5_000));

        await DispatchOnceAsync(services);
        await DispatchOnceAsync(services);

        Assert.Equal(2, await postgres.ScalarAsync<int>($"SELECT retry_count FROM outbox_messages WHERE id = '{id}'", db));
        Assert.Equal(OutboxMessage.MaxErrorLength, await postgres.ScalarAsync<int>($"SELECT length(last_error) FROM outbox_messages WHERE id = '{id}'", db));
        Assert.Equal(0L, await postgres.ScalarAsync<long>($"SELECT count(*) FROM outbox_messages WHERE id = '{id}' AND processed_on_utc IS NOT NULL", db));

        publisher.Fail = _ => null;
        await DispatchOnceAsync(services);
        Assert.Single(publisher.Published);
        Assert.Equal(1L, await postgres.ScalarAsync<long>($"SELECT count(*) FROM outbox_messages WHERE id = '{id}' AND processed_on_utc IS NOT NULL", db));
    }

    [Fact]
    public async Task Rows_reaching_max_retries_are_dead_lettered_and_no_longer_claimed()
    {
        var (services, publisher, db) = await SetupAsync();
        await using var _ = services;
        var id = (await StageAsync(services, 1))[0];
        await postgres.ScalarAsync<object>($"UPDATE outbox_messages SET retry_count = {OutboxMessage.MaxRetries - 1} WHERE id = '{id}'", db);
        publisher.Fail = _ => new TimeoutException("broker down");

        Assert.Equal(1, await DispatchOnceAsync(services));
        Assert.Equal(OutboxMessage.MaxRetries, await postgres.ScalarAsync<int>($"SELECT retry_count FROM outbox_messages WHERE id = '{id}'", db));

        publisher.Fail = _ => null;
        Assert.Equal(0, await DispatchOnceAsync(services));
        Assert.Empty(publisher.Published);
    }
}
