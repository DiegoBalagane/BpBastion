using BpBastion.Application.Identity;
using BpBastion.Contracts.Accounts;
using BpBastion.Infrastructure.Messaging;
using MassTransit;

namespace BpBastion.Worker.Consumers;

/// <summary>Confirmation and password-reset e-mails (ADR 0040). Logs ids only; never the address or the token.</summary>
public sealed partial class SendAccountEmailConsumer(SendAccountEmailHandler handler, ILogger<SendAccountEmailConsumer> logger)
    : IConsumer<AccountEmailRequested>
{
    public async Task Consume(ConsumeContext<AccountEmailRequested> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var message = context.Message;
        var sent = await handler.HandleAsync(message.RequestId, message.UserId, context.CancellationToken);
        Log(logger, sent, message.RequestId);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Account e-mail sent: {Sent}, request {RequestId}.")]
    private static partial void Log(ILogger logger, bool sent, Guid requestId);
}

/// <summary>Queue <c>account-email</c>: modest concurrency, the SMTP server sets the pace.</summary>
public sealed class SendAccountEmailConsumerDefinition : ConsumerDefinition<SendAccountEmailConsumer>
{
    private const int PrefetchCount = 8;
    private const int ConcurrentMessages = 2;

    private readonly MessagingOptions _options;

    public SendAccountEmailConsumerDefinition(MessagingOptions options)
    {
        _options = options;
        EndpointName = QueueNames.AccountEmail;
    }

    protected override void ConfigureConsumer(
        IReceiveEndpointConfigurator endpointConfigurator,
        IConsumerConfigurator<SendAccountEmailConsumer> consumerConfigurator,
        IRegistrationContext context)
    {
        ArgumentNullException.ThrowIfNull(endpointConfigurator);
        endpointConfigurator.UseBpResilience(context, _options, PrefetchCount, ConcurrentMessages);
    }
}
