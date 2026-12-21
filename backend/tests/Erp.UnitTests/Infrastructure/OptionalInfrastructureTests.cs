using System.Collections.Concurrent;
using Erp.Application.Common.Caching;
using Erp.Application.Common.IntegrationEvents;
using Erp.Application.Common.Interfaces;
using Erp.Infrastructure;
using Erp.Infrastructure.Caching;
using Erp.Infrastructure.Messaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Erp.UnitTests.Infrastructure;

/// <summary>
/// Finding 07: the deployment needed Redis and RabbitMQ, which cannot run on the free 256 MB host, so the
/// API could not start there at all. Both are now optional: without them the API runs on SQL Server alone,
/// with an in-process cache and an in-process event dispatcher behind the same interfaces. With them
/// configured, the real ones are used.
/// </summary>
public class OptionalInfrastructureTests
{
    private static ServiceProvider BuildServices(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<ICurrentUserService>(new FakeCurrentUser());
        services.AddInfrastructure(configuration);

        return services.BuildServiceProvider();
    }

    private static Dictionary<string, string?> Alone() => new()
    {
        ["Database:Provider"] = "InMemory",
        ["Database:InMemoryName"] = $"erp-alone-{Guid.NewGuid():N}",
        ["ConnectionStrings:Default"] = "Server=localhost;Database=ErpDb;User Id=sa;Password=x;TrustServerCertificate=True",
        ["Redis:Enabled"] = "false",
        ["Redis:ConnectionString"] = "",
        ["RabbitMq:Enabled"] = "false",
        ["RabbitMq:HostName"] = "",
        ["Hangfire:Enabled"] = "false"
    };

    [Fact]
    public void WithNoRedisConfigured_TheCacheIsInProcess()
    {
        using var provider = BuildServices(Alone());

        Assert.IsType<InMemoryCacheService>(provider.GetRequiredService<ICacheService>());
    }

    [Fact]
    public void WithNoBrokerConfigured_TheBusAndTheDispatcherAreInProcess()
    {
        using var provider = BuildServices(Alone());

        Assert.IsType<InProcessMessageBus>(provider.GetRequiredService<IMessageBus>());
        Assert.Contains(provider.GetServices<IHostedService>(), s => s is InProcessEventDispatcher);
        Assert.DoesNotContain(provider.GetServices<IHostedService>(), s => s is RabbitMqConsumerService);
    }

    [Fact]
    public void WithRedisConfigured_TheRealCacheIsUsed()
    {
        var settings = Alone();
        settings["Redis:Enabled"] = "true";
        settings["Redis:ConnectionString"] = "localhost:6379";

        using var provider = BuildServices(settings);

        Assert.IsType<RedisCacheService>(provider.GetRequiredService<ICacheService>());
    }

    [Fact]
    public void WithABrokerConfigured_TheRealBusAndConsumerAreUsed()
    {
        var settings = Alone();
        settings["RabbitMq:Enabled"] = "true";
        settings["RabbitMq:HostName"] = "rabbitmq";

        using var provider = BuildServices(settings);

        Assert.IsType<RabbitMqMessageBus>(provider.GetRequiredService<IMessageBus>());
        Assert.Contains(provider.GetServices<IHostedService>(), s => s is RabbitMqConsumerService);
        Assert.DoesNotContain(provider.GetServices<IHostedService>(), s => s is InProcessEventDispatcher);
    }

    [Fact]
    public async Task TheInProcessCache_BehavesLikeTheRedisOne()
    {
        using var cache = new Microsoft.Extensions.Caching.Memory.MemoryCache(
            new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions());
        var service = new InMemoryCacheService(cache, NullLogger<InMemoryCacheService>.Instance);

        await service.SetAsync("k", 41, TimeSpan.FromMinutes(1));
        Assert.Equal(41, await service.GetAsync<int>("k"));

        var calls = 0;
        var value = await service.GetOrSetAsync("miss", _ =>
        {
            Interlocked.Increment(ref calls);
            return Task.FromResult("loaded");
        }, TimeSpan.FromMinutes(1));

        Assert.Equal("loaded", value);
        Assert.Equal("loaded", await service.GetOrSetAsync("miss", _ =>
        {
            Interlocked.Increment(ref calls);
            return Task.FromResult("loaded again");
        }, TimeSpan.FromMinutes(1)));
        Assert.Equal(1, calls);

        await service.RemoveAsync("k");
        Assert.Equal(0, await service.GetAsync<int>("k"));
    }

    [Fact]
    public async Task TheInProcessCache_CollapsesConcurrentMissesIntoOneLoad()
    {
        using var cache = new Microsoft.Extensions.Caching.Memory.MemoryCache(
            new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions());
        var service = new InMemoryCacheService(cache, NullLogger<InMemoryCacheService>.Instance);

        var loads = 0;
        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => service.GetOrSetAsync("hot", async ct =>
        {
            Interlocked.Increment(ref loads);
            await Task.Delay(20, ct);
            return "value";
        }, TimeSpan.FromMinutes(1))));

        Assert.All(results, r => Assert.Equal("value", r));
        Assert.Equal(1, loads);
    }

    private sealed class RecordingProcessor : IIntegrationEventProcessor
    {
        public ConcurrentQueue<(string EventName, string Payload)> Handled { get; } = new();
        public TaskCompletionSource<(string, string)> FirstEvent { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<bool> ProcessAsync(string eventName, string payload, CancellationToken ct = default)
        {
            Handled.Enqueue((eventName, payload));
            FirstEvent.TrySetResult((eventName, payload));
            return Task.FromResult(true);
        }
    }

    [Fact]
    public async Task TheInProcessDispatcher_AppliesPublishedEventsThroughTheSameProcessor()
    {
        var processor = new RecordingProcessor();
        var services = new ServiceCollection();
        services.AddSingleton<IIntegrationEventProcessor>(processor);
        using var provider = services.BuildServiceProvider();

        var bus = new InProcessMessageBus(NullLogger<InProcessMessageBus>.Instance);
        var dispatcher = new InProcessEventDispatcher(
            bus, provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<InProcessEventDispatcher>.Instance);

        await dispatcher.StartAsync(CancellationToken.None);
        try
        {
            await bus.PublishAsync(
                new OrderCreatedEvent(Guid.NewGuid(), Guid.NewGuid(), "ORD-1", Guid.NewGuid(), Guid.NewGuid(), 10m,
                    DateTime.UtcNow),
                RoutingKeys.OrderCreated);

            var handled = await processor.FirstEvent.Task.WaitAsync(TimeSpan.FromSeconds(10));

            // The routing key, which is the name the processor switches on, not the CLR type name.
            Assert.Equal(RoutingKeys.OrderCreated, handled.Item1);
            Assert.Contains("ORD-1", handled.Item2);
        }
        finally
        {
            await dispatcher.StopAsync(CancellationToken.None);
        }
    }
}
