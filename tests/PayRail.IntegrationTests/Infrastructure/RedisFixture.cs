using Testcontainers.Redis;

[assembly: AssemblyFixture(typeof(PayRail.IntegrationTests.Infrastructure.RedisFixture))]

namespace PayRail.IntegrationTests.Infrastructure;

public sealed class RedisFixture : IAsyncLifetime
{
    private readonly RedisContainer _container = new RedisBuilder("redis:7-alpine").Build();

    public string ConnectionString => _container.GetConnectionString();

    public ValueTask InitializeAsync() => new(_container.StartAsync());

    public ValueTask DisposeAsync() => _container.DisposeAsync();
}
