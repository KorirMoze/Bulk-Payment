using Testcontainers.RabbitMq;

[assembly: AssemblyFixture(typeof(PayRail.IntegrationTests.Infrastructure.RabbitMqFixture))]

namespace PayRail.IntegrationTests.Infrastructure;

public sealed class RabbitMqFixture : IAsyncLifetime
{
    private readonly RabbitMqContainer _container = new RabbitMqBuilder("rabbitmq:4-management-alpine").Build();

    public string ConnectionString => _container.GetConnectionString();

    public ValueTask InitializeAsync() => new(_container.StartAsync());

    public ValueTask DisposeAsync() => _container.DisposeAsync();
}
