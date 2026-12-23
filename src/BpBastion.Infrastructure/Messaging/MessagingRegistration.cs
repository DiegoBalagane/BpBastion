using BpBastion.Infrastructure.Persistence;
using MassTransit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BpBastion.Infrastructure.Messaging;

/// <summary>Which side of the outbox a process is on (ADR 0018).</summary>
public enum MessagingRole
{
    /// <summary>Writes integration events into the bus outbox and runs its delivery service. Has no consumers.</summary>
    Publisher,

    /// <summary>Hosts consumers behind the consumer inbox/outbox; scheduled redelivery through Quartz.</summary>
    Consumer,
}

public static class MessagingRegistration
{
    /// <summary>
    /// MassTransit on RabbitMQ with the EF Core transactional outbox bound to <see cref="BpDbContext"/> (NFR-REL).
    /// <paramref name="configure"/> adds consumers or the scheduler; <paramref name="configureBus"/> tunes the bus.
    /// <paramref name="busOutbox"/> lets a consumer host also publish from outside a consumer (a Quartz job) through
    /// the bus outbox; the Publisher role always has it (ADR 0024).
    /// </summary>
    public static IServiceCollection AddBpMessaging(
        this IServiceCollection services,
        IConfiguration configuration,
        MessagingRole role,
        Action<IBusRegistrationConfigurator, MessagingOptions>? configure = null,
        Action<IBusRegistrationContext, IBusFactoryConfigurator>? configureBus = null,
        bool busOutbox = false)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var options = configuration.GetSection(MessagingOptions.SectionName).Get<MessagingOptions>() ?? new MessagingOptions();
        options.ApplyDefaults();
        var errors = options.Validate();
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(string.Join(' ', errors));
        }

        services.AddSingleton(options);
        services.AddMassTransit(x =>
        {
            x.AddEntityFrameworkOutbox<BpDbContext>(o =>
            {
                // UPDLOCK/ROWLOCK row locking on bp.OutboxState / bp.InboxState (ADR 0018).
                o.UseSqlServer();
                o.QueryDelay = options.Outbox.QueryDelay;
                o.QueryTimeout = options.Outbox.QueryTimeout;
                o.DuplicateDetectionWindow = options.Outbox.DuplicateDetectionWindow;
                if (role == MessagingRole.Publisher || busOutbox)
                {
                    // Scoped IPublishEndpoint writes to the outbox; the delivery service relays committed rows.
                    o.UseBusOutbox();
                }

                if (role == MessagingRole.Publisher)
                {
                    // Inbox rows are written and cleaned up by the consumer process only.
                    o.DisableInboxCleanupService();
                }
            });

            configure?.Invoke(x, options);

            if (options.Transport == MessagingTransport.InMemory)
            {
                x.UsingInMemory((context, cfg) =>
                {
                    configureBus?.Invoke(context, cfg);
                    cfg.ConfigureEndpoints(context);
                });
                return;
            }

            x.UsingRabbitMq((context, cfg) =>
            {
                var rabbit = options.RabbitMq;
                cfg.Host(rabbit.Host, rabbit.Port, rabbit.VirtualHost, h =>
                {
                    h.Username(rabbit.Username);
                    h.Password(rabbit.Password);
                });
                configureBus?.Invoke(context, cfg);
                cfg.ConfigureEndpoints(context);
            });
        });

        // The Api must serve requests while the broker is down: the outbox keeps the messages meanwhile.
        services.Configure<MassTransitHostOptions>(o => o.WaitUntilStarted = false);
        return services;
    }

    /// <summary>
    /// NFR-RES pipeline for one receive endpoint, outermost first: scheduled redelivery (Quartz, ADR 0020), then
    /// immediate retries, then the EF consumer inbox/outbox, so every retry runs in a fresh transaction and an
    /// already consumed message id is acknowledged without running the consumer again.
    /// <paramref name="redeliveryIntervals"/> overrides the global intervals for queues with a tighter time budget
    /// (the report steps, ADR 0022).
    /// </summary>
    public static void UseBpResilience(
        this IReceiveEndpointConfigurator endpoint,
        IRegistrationContext context,
        MessagingOptions options,
        int prefetchCount,
        int concurrentMessageLimit,
        IReadOnlyList<TimeSpan>? redeliveryIntervals = null)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(options);

        endpoint.PrefetchCount = prefetchCount;
        endpoint.ConcurrentMessageLimit = concurrentMessageLimit;
        endpoint.UseScheduledRedelivery(r => r.Intervals([.. redeliveryIntervals ?? options.Retry.RedeliveryIntervals]));
        endpoint.UseMessageRetry(r => r.Immediate(options.Retry.ImmediateRetries));
        endpoint.UseEntityFrameworkOutbox<BpDbContext>(context);
    }
}

public static class DeadLetterReplayRegistration
{
    /// <summary>Admin replay of <c>_error</c> queues (spec 5.5). Needs <see cref="MessagingOptions"/> from <c>AddBpMessaging</c>.</summary>
    public static IServiceCollection AddDeadLetterReplay(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<BpBastion.Application.Messaging.IDeadLetterReplayer, RabbitMqDeadLetterReplayer>();
        return services;
    }
}
