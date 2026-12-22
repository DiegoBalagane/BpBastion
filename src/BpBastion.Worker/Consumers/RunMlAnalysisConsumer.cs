using BpBastion.Application.Analysis;
using BpBastion.Application.Privacy;
using BpBastion.Contracts.Analysis;
using BpBastion.Domain.Common;
using BpBastion.Infrastructure.Messaging;
using MassTransit;

namespace BpBastion.Worker.Consumers;

/// <summary>
/// <c>RunMlAnalysis</c> (spec 5.4.D): runs <c>mlnet-spike</c> and <c>mlnet-changepoint</c> for one user and stores the
/// findings with the BR-13 dedup logic. New alerts become <c>AlertRaised</c> messages in the consumer outbox, in the same
/// transaction as the alert rows. Each invocation resolves its own scoped services and the scorer creates its own
/// MLContext, so concurrent messages share no mutable state. Logs ids and counters only.
/// </summary>
public sealed partial class RunMlAnalysisConsumer(
    RunAnalysisHandler handler,
    IHealthConsentReader consent,
    ILogger<RunMlAnalysisConsumer> logger)
    : IConsumer<RunMlAnalysis>
{
    public async Task Consume(ConsumeContext<RunMlAnalysis> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var message = context.Message;
        var userId = new UserId(message.UserId);

        // The consent may have been withdrawn while the command waited (ADR 0042).
        if (!await consent.IsActiveAsync(userId, context.CancellationToken))
        {
            LogNoConsent(logger, message.RequestId);
            return;
        }

        var summary = await handler.HandleAsync(userId, message.From, message.To, context.CancellationToken);
        Log(
            logger,
            message.RequestId,
            message.Trigger,
            summary.Findings,
            summary.NewAlerts,
            summary.SkippedDetectors,
            summary.Superseded,
            summary.Reopened);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "ML analysis {RequestId} skipped: no consent in force.")]
    private static partial void LogNoConsent(ILogger logger, Guid requestId);

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "ML analysis {RequestId} ({Trigger}): {Findings} finding(s), {NewAlerts} new alert(s), {Skipped} detector(s) without enough data, {Superseded} superseded, {Reopened} reopened.")]
    private static partial void Log(ILogger logger, Guid requestId, string trigger, int findings, int newAlerts, int skipped, int superseded, int reopened);
}

/// <summary>
/// Queue <c>analysis-batch</c> (spec 5.5): CPU-bound work, so low concurrency; the prefetch only keeps a few commands ready.
/// </summary>
public sealed class RunMlAnalysisConsumerDefinition : ConsumerDefinition<RunMlAnalysisConsumer>
{
    private const int PrefetchCount = 4;
    private const int ConcurrentMessages = 2;

    private readonly MessagingOptions _options;

    public RunMlAnalysisConsumerDefinition(MessagingOptions options)
    {
        _options = options;
        EndpointName = QueueNames.AnalysisBatch;
    }

    protected override void ConfigureConsumer(
        IReceiveEndpointConfigurator endpointConfigurator,
        IConsumerConfigurator<RunMlAnalysisConsumer> consumerConfigurator,
        IRegistrationContext context)
    {
        ArgumentNullException.ThrowIfNull(endpointConfigurator);
        endpointConfigurator.UseBpResilience(context, _options, PrefetchCount, ConcurrentMessages);
    }
}
