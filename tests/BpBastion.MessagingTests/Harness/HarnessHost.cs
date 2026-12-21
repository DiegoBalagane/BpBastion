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

    private HarnessHost(ServiceProvider provider, ITestHarness harness)
    {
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
        return new HarnessHost(provider, harness);
    }

    /// <summary>Waits until the consumer inbox has committed the message and handed its outbox to the broker.</summary>
    public static Task UntilConsumedAsync(Containers containers, Guid messageId) => Poll.UntilAsync(
        async () => await containers.ScalarAsync<int>(
            "SELECT COUNT(*) FROM bp.InboxState WHERE MessageId = @messageId AND Delivered IS NOT NULL",
            new { messageId }) == 1,
        $"message {messageId} consumed");

    /// <summary>
    /// Publishes a second copy of an already consumed message and waits until the inbox has looked at it.
    /// ReceiveCount grows with every inbox pass, so only its increase says something.
    /// </summary>
    public async Task PublishDuplicateAsync<T>(Containers containers, T message, Guid messageId)
        where T : class
    {
        const string Passes = "SELECT ReceiveCount FROM bp.InboxState WHERE MessageId = @messageId";
        var before = await containers.ScalarAsync<int>(Passes, new { messageId });
        await Harness.Bus.Publish(message, c => c.MessageId = messageId);
        await Poll.UntilAsync(
            async () => await containers.ScalarAsync<int>(Passes, new { messageId }) > before,
            $"duplicate of {messageId} seen by the inbox");
    }

    public async ValueTask DisposeAsync()
    {
        await Harness.Stop();
        await _provider.DisposeAsync();
    }
}
