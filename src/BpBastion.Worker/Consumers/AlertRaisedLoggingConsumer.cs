using BpBastion.Contracts.Alerts;
using BpBastion.Infrastructure.Messaging;
using MassTransit;

namespace BpBastion.Worker.Consumers;

/// <summary>
/// Placeholder for <c>SendAlertNotification</c> (S06b): proves delivery through the outbox, inbox and resilience
/// pipeline. Logs ids and delivery counters only, never the alert's content.
/// </summary>
public sealed partial class AlertRaisedLoggingConsumer(ILogger<AlertRaisedLoggingConsumer> logger) : IConsumer<AlertRaised>
{
    public Task Consume(ConsumeContext<AlertRaised> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var retryAttempt = context.GetRetryAttempt();
        var redeliveryCount = context.GetRedeliveryCount();
        LogConsumed(logger, context.Message.AlertId, context.MessageId, retryAttempt, redeliveryCount);

        return Task.CompletedTask;
    }

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "AlertRaised consumed: alert {AlertId}, message {MessageId}, retry {RetryAttempt}, redelivery {RedeliveryCount}.")]
    private static partial void LogConsumed(ILogger logger, Guid alertId, Guid? messageId, int retryAttempt, int redeliveryCount);
}

/// <summary>Queue <c>alert-notifications</c> (spec 5.5) with the NFR-RES pipeline and explicit flow control.</summary>
public sealed class AlertRaisedLoggingConsumerDefinition : ConsumerDefinition<AlertRaisedLoggingConsumer>
{
    // Alert e-mails are few and cheap; a small prefetch keeps unacknowledged messages low if the Worker dies.
    private const int PrefetchCount = 16;
    private const int ConcurrentMessages = 4;

    private readonly MessagingOptions _options;

    public AlertRaisedLoggingConsumerDefinition(MessagingOptions options)
    {
        _options = options;
        EndpointName = QueueNames.AlertNotifications;
    }

    protected override void ConfigureConsumer(
        IReceiveEndpointConfigurator endpointConfigurator,
        IConsumerConfigurator<AlertRaisedLoggingConsumer> consumerConfigurator,
        IRegistrationContext context)
    {
        ArgumentNullException.ThrowIfNull(endpointConfigurator);
        endpointConfigurator.UseBpResilience(context, _options, PrefetchCount, ConcurrentMessages);
    }
}
