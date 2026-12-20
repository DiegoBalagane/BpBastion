using BpBastion.Application.Reminders;
using BpBastion.Contracts.Reminders;
using BpBastion.Domain.Common;
using BpBastion.Domain.Measurements;
using BpBastion.Infrastructure.Messaging;
using MassTransit;

namespace BpBastion.Worker.Consumers;

/// <summary>
/// <c>SendReminder</c> (spec 5.4.C): the Polish reminder e-mail for a <see cref="SlotReminderDue"/>. Idempotent through
/// the consumer inbox (message id = reminder id). Logs ids, the slot and counters only; no address, no e-mail body.
/// </summary>
public sealed partial class SendReminderConsumer(SendReminderHandler handler, ILogger<SendReminderConsumer> logger)
    : IConsumer<SlotReminderDue>
{
    public async Task Consume(ConsumeContext<SlotReminderDue> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var message = context.Message;
        if (!Enum.TryParse<Slot>(message.Slot, ignoreCase: false, out var slot) || !Enum.IsDefined(slot))
        {
            // A contract violation cannot be fixed by retrying: let the message go to _error for inspection.
            throw new InvalidOperationException($"Unknown slot '{message.Slot}' in SlotReminderDue {message.ReminderId}.");
        }

        var outcome = await handler.HandleAsync(new UserId(message.UserId), message.LocalDate, slot, context.CancellationToken);
        var retryAttempt = context.GetRetryAttempt();
        var redeliveryCount = context.GetRedeliveryCount();
        Log(logger, outcome, message.ReminderId, slot, retryAttempt, redeliveryCount);
    }

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Slot reminder {Outcome}: reminder {ReminderId}, slot {Slot}, retry {RetryAttempt}, redelivery {RedeliveryCount}.")]
    private static partial void Log(ILogger logger, ReminderOutcome outcome, Guid reminderId, Slot slot, int retryAttempt, int redeliveryCount);
}

/// <summary>Queue <c>reminders</c> (spec 5.5): modest concurrency, the SMTP server sets the pace.</summary>
public sealed class SendReminderConsumerDefinition : ConsumerDefinition<SendReminderConsumer>
{
    private const int PrefetchCount = 8;
    private const int ConcurrentMessages = 2;

    private readonly MessagingOptions _options;

    public SendReminderConsumerDefinition(MessagingOptions options)
    {
        _options = options;
        EndpointName = QueueNames.Reminders;
    }

    protected override void ConfigureConsumer(
        IReceiveEndpointConfigurator endpointConfigurator,
        IConsumerConfigurator<SendReminderConsumer> consumerConfigurator,
        IRegistrationContext context)
    {
        ArgumentNullException.ThrowIfNull(endpointConfigurator);
        endpointConfigurator.UseBpResilience(context, _options, PrefetchCount, ConcurrentMessages);
    }
}
