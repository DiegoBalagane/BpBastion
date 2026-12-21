using System.Collections.Concurrent;
using BpBastion.Application.Abstractions;
using BpBastion.Infrastructure;
using BpBastion.Infrastructure.Messaging;
using BpBastion.Infrastructure.Persistence;
using BpBastion.MessagingTests.Support;
using MassTransit;
using MassTransit.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Quartz;
using NSubstitute;

namespace BpBastion.MessagingTests.Harness;

/// <summary>
/// The production consumer definitions (so the real resilience pipeline: scheduled redelivery, immediate retries, EF
/// inbox/outbox on SQL Server) on MassTransit's in-memory test harness, with Quartz as the message scheduler.
/// </summary>
internal sealed class HarnessHost : IAsyncDisposable
{
    public const int ImmediateRetries = 2;

    /// <summary>Errors logged by any harness, for diagnosing a failed test.</summary>
    public static readonly ErrorLog Logs = new();

    private readonly ServiceProvider _provider;

    private readonly ReceiveCounter _receives;

    private HarnessHost(ServiceProvider provider, ITestHarness harness, ReceiveCounter receives)
    {
        _receives = receives;
        _provider = provider;
        Harness = harness;
    }

    public ITestHarness Harness { get; }

    public IServiceProvider Services => _provider;

    public static async Task<HarnessHost> StartAsync(
        Containers containers,
        Action<IBusRegistrationConfigurator> bus,
        Action<IServiceCollection>? services = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:BpBastion"] = containers.ConnectionString,
            })
            .Build();

        var collection = new ServiceCollection();
        // Never disposed: Quartz keeps the logger factory in a static field across hosts.
        collection.AddSingleton<ILoggerFactory>(Logs);
        collection.AddLogging();
        collection.AddPersistence(configuration);
        collection.AddSingleton(Substitute.For<IBpMetrics>());

        var messaging = new MessagingOptions
        {
            Retry = new RetryOptions
            {
                ImmediateRetries = ImmediateRetries,
                RedeliveryIntervals = [TimeSpan.FromSeconds(1)],
            },
        };
        collection.AddSingleton(messaging);
        services?.Invoke(collection);

        collection.AddMassTransitTestHarness(x =>
        {
            x.SetTestTimeouts(testTimeout: TimeSpan.FromSeconds(60), testInactivityTimeout: TimeSpan.FromSeconds(10));
            x.AddEntityFrameworkOutbox<BpDbContext>(o =>
            {
                o.UseSqlServer();
                o.DisableInboxCleanupService();
            });
            x.AddPublishMessageScheduler();
            x.AddQuartzConsumers();
            bus(x);
            x.UsingInMemory((context, cfg) =>
            {
                cfg.UsePublishMessageScheduler();
                cfg.ConfigureEndpoints(context);
            });
        });
        collection.AddQuartz(q => q.SchedulerName = "harness-" + Guid.NewGuid().ToString("N"));

        var provider = collection.BuildServiceProvider(validateScopes: true);
        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Start();
        var receives = new ReceiveCounter();
        harness.Bus.ConnectReceiveObserver(receives);
        return new HarnessHost(provider, harness, receives);
    }

    /// <summary>
    /// Waits until the transport has handed the message to an endpoint <paramref name="times"/> times and each delivery
    /// ran to its end. Independent of the inbox, so a duplicate is observed with or without it.
    /// </summary>
    public Task UntilReceivedAsync(Guid messageId, int times = 1) =>
        Poll.UntilAsync(() => _receives.Count(messageId) >= times, $"{times} finished delivery(ies) of {messageId}");

    public async Task PublishDuplicateAsync<T>(T message, Guid messageId)
        where T : class
    {
        await UntilReceivedAsync(messageId);
        await Harness.Bus.Publish(message, c => c.MessageId = messageId);
        await UntilReceivedAsync(messageId, 2);
    }

    public async ValueTask DisposeAsync()
    {
        await Harness.Stop();
        await _provider.DisposeAsync();
    }
}

/// <summary>Finished deliveries (consumed or faulted) per message id.</summary>
internal sealed class ReceiveCounter : IReceiveObserver
{
    private readonly ConcurrentDictionary<Guid, int> _counts = new();

    public int Count(Guid messageId) => _counts.GetValueOrDefault(messageId);

    public Task PreReceive(ReceiveContext context) => Task.CompletedTask;

    public Task PostReceive(ReceiveContext context) => Record(context);

    public Task ReceiveFault(ReceiveContext context, Exception exception) => Record(context);

    public Task PostConsume<T>(ConsumeContext<T> context, TimeSpan duration, string consumerType)
        where T : class => Task.CompletedTask;

    public Task ConsumeFault<T>(ConsumeContext<T> context, TimeSpan duration, string consumerType, Exception exception)
        where T : class => Task.CompletedTask;

    private Task Record(ReceiveContext context)
    {
        if (context.GetMessageId() is { } id)
        {
            _counts.AddOrUpdate(id, 1, (_, n) => n + 1);
        }

        return Task.CompletedTask;
    }
}
