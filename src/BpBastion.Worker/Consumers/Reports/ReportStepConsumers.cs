using BpBastion.Application.Reports;
using BpBastion.Contracts.Reports;
using BpBastion.Domain.Common;
using BpBastion.Infrastructure.Messaging;
using BpBastion.Infrastructure.Reports;
using MassTransit;

namespace BpBastion.Worker.Consumers.Reports;

// The three step consumers of the report saga (spec 5.4.B, ADR 0022/0023). Thin: the work lives in the Application
// handlers. A handler returning "nothing" means the report was erased meanwhile: no reply, so nothing is published.
// Any exception ends, after the S06a retries and the report-step redeliveries, as Fault<T> and fails the saga.

/// <summary>Step 1 (<c>report-collect</c>): one stored-procedure round trip, snapshot to storage.</summary>
public sealed class CollectReportDataConsumer(CollectReportDataHandler handler) : IConsumer<CollectReportData>
{
    public async Task Consume(ConsumeContext<CollectReportData> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var m = context.Message;
        var key = await handler.HandleAsync(m.ReportId, new UserId(m.UserId), m.From, m.To, context.CancellationToken);
        if (key is not null)
        {
            await context.Publish(new ReportDataCollected(m.ReportId, m.UserId, key));
        }
    }
}

/// <summary>Step 2 (<c>report-render</c>, concurrency 2): PDF from the snapshot.</summary>
public sealed class RenderReportPdfConsumer(RenderReportPdfHandler handler) : IConsumer<RenderReportPdf>
{
    public async Task Consume(ConsumeContext<RenderReportPdf> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var m = context.Message;
        var key = await handler.HandleAsync(m.ReportId, new UserId(m.UserId), m.DataKey, context.CancellationToken);
        if (key is not null)
        {
            await context.Publish(new ReportPdfRendered(m.ReportId, m.UserId, key));
        }
    }
}

/// <summary>Step 3 (<c>report-email</c>): the PDF as an attachment, through the S06b sender.</summary>
public sealed class SendReportEmailConsumer(SendReportEmailHandler handler) : IConsumer<SendReportEmail>
{
    public async Task Consume(ConsumeContext<SendReportEmail> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var m = context.Message;
        if (await handler.HandleAsync(m.ReportId, new UserId(m.UserId), m.PdfKey, context.CancellationToken))
        {
            await context.Publish(new ReportEmailSent(m.ReportId, m.UserId));
        }
    }
}

/// <summary>
/// Step queues (spec 5.5): <c>report-collect</c>, <c>report-render</c> (concurrency 2, spec), <c>report-email</c>.
/// Same pipeline as every consumer, with the report step redelivery intervals so a fault lands before the saga timeout.
/// </summary>
public abstract class ReportStepDefinition<TConsumer> : ConsumerDefinition<TConsumer>
    where TConsumer : class, IConsumer
{
    private readonly MessagingOptions _messaging;
    private readonly ReportOptions _reports;
    private readonly int _prefetch;
    private readonly int _concurrency;

    protected ReportStepDefinition(MessagingOptions messaging, ReportOptions reports, string queue, int prefetch, int concurrency)
    {
        _messaging = messaging;
        _reports = reports;
        _prefetch = prefetch;
        _concurrency = concurrency;
        EndpointName = queue;
    }

    protected override void ConfigureConsumer(
        IReceiveEndpointConfigurator endpointConfigurator,
        IConsumerConfigurator<TConsumer> consumerConfigurator,
        IRegistrationContext context)
    {
        ArgumentNullException.ThrowIfNull(endpointConfigurator);
        endpointConfigurator.UseBpResilience(context, _messaging, _prefetch, _concurrency, _reports.StepRedeliveryIntervals);
    }
}

public sealed class CollectReportDataConsumerDefinition(MessagingOptions messaging, ReportOptions reports)
    : ReportStepDefinition<CollectReportDataConsumer>(messaging, reports, QueueNames.ReportCollect, prefetch: 8, concurrency: 4);

public sealed class RenderReportPdfConsumerDefinition(MessagingOptions messaging, ReportOptions reports)
    : ReportStepDefinition<RenderReportPdfConsumer>(messaging, reports, QueueNames.ReportRender, prefetch: 2, concurrency: 2);

public sealed class SendReportEmailConsumerDefinition(MessagingOptions messaging, ReportOptions reports)
    : ReportStepDefinition<SendReportEmailConsumer>(messaging, reports, QueueNames.ReportEmail, prefetch: 8, concurrency: 2);
