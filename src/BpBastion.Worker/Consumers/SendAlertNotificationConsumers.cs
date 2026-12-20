using BpBastion.Application.Notifications;
using BpBastion.Contracts.Alerts;
using AlertId = BpBastion.Domain.Analysis.AlertId;
using BpBastion.Domain.Common;
using BpBastion.Infrastructure.Messaging;
using MassTransit;

namespace BpBastion.Worker.Consumers;

/// <summary>
/// <c>SendAlertNotification</c> for routine alerts (queue <c>alert-notifications</c>). Idempotent through the
/// consumer inbox (message id = alert id). Logs ids and counters only; the e-mail body stays out of the logs.
/// </summary>
public sealed partial class SendAlertNotificationConsumer(
    SendAlertNotificationHandler handler,
    ILogger<SendAlertNotificationConsumer> logger) : IConsumer<AlertRaised>
{
    public async Task Consume(ConsumeContext<AlertRaised> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var message = context.Message;
        var outcome = await handler.HandleAsync(new AlertId(message.AlertId), new UserId(message.UserId), context.CancellationToken);
        var retryAttempt = context.GetRetryAttempt();
        var redeliveryCount = context.GetRedeliveryCount();
        Log(logger, outcome, message.AlertId, context.MessageId, retryAttempt, redeliveryCount);
    }

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Alert notification {Outcome}: alert {AlertId}, message {MessageId}, retry {RetryAttempt}, redelivery {RedeliveryCount}.")]
    private static partial void Log(
        ILogger logger, AlertNotificationOutcome outcome, Guid alertId, Guid? messageId, int retryAttempt, int redeliveryCount);
}

/// <summary><c>SendAlertNotification</c> for Critical alerts (BR-7), read from their own queue (ADR 0021).</summary>
public sealed partial class SendCriticalAlertNotificationConsumer(
    SendAlertNotificationHandler handler,
    ILogger<SendCriticalAlertNotificationConsumer> logger) : IConsumer<CriticalAlertRaised>
{
    public async Task Consume(ConsumeContext<CriticalAlertRaised> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var message = context.Message;
        var outcome = await handler.HandleAsync(new AlertId(message.AlertId), new UserId(message.UserId), context.CancellationToken);
        var retryAttempt = context.GetRetryAttempt();
        var redeliveryCount = context.GetRedeliveryCount();
        Log(logger, outcome, message.AlertId, context.MessageId, retryAttempt, redeliveryCount);
    }

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Critical alert notification {Outcome}: alert {AlertId}, message {MessageId}, retry {RetryAttempt}, redelivery {RedeliveryCount}.")]
    private static partial void Log(
        ILogger logger, AlertNotificationOutcome outcome, Guid alertId, Guid? messageId, int retryAttempt, int redeliveryCount);
}

/// <summary>Queue <c>alert-notifications</c> (spec 5.5): modest concurrency, the SMTP server sets the pace.</summary>
public sealed class SendAlertNotificationConsumerDefinition : ConsumerDefinition<SendAlertNotificationConsumer>
{
    private const int PrefetchCount = 8;
    private const int ConcurrentMessages = 2;

    private readonly MessagingOptions _options;

    public SendAlertNotificationConsumerDefinition(MessagingOptions options)
    {
        _options = options;
        EndpointName = QueueNames.AlertNotifications;
    }

    protected override void ConfigureConsumer(
        IReceiveEndpointConfigurator endpointConfigurator,
        IConsumerConfigurator<SendAlertNotificationConsumer> consumerConfigurator,
        IRegistrationContext context)
    {
        ArgumentNullException.ThrowIfNull(endpointConfigurator);
        endpointConfigurator.UseBpResilience(context, _options, PrefetchCount, ConcurrentMessages);
    }
}

/// <summary>
/// Queue <c>alert-notifications-critical</c>: its own concurrency, so a backlog of routine alerts or a slow batch of
/// them never delays a critical one. Higher concurrency, small prefetch (few, urgent messages).
/// </summary>
public sealed class SendCriticalAlertNotificationConsumerDefinition : ConsumerDefinition<SendCriticalAlertNotificationConsumer>
{
    private const int PrefetchCount = 4;
    private const int ConcurrentMessages = 4;

    private readonly MessagingOptions _options;

    public SendCriticalAlertNotificationConsumerDefinition(MessagingOptions options)
    {
        _options = options;
        EndpointName = QueueNames.AlertNotificationsCritical;
    }

    protected override void ConfigureConsumer(
        IReceiveEndpointConfigurator endpointConfigurator,
        IConsumerConfigurator<SendCriticalAlertNotificationConsumer> consumerConfigurator,
        IRegistrationContext context)
    {
        ArgumentNullException.ThrowIfNull(endpointConfigurator);
        endpointConfigurator.UseBpResilience(context, _options, PrefetchCount, ConcurrentMessages);
    }
}
