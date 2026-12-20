using BpBastion.Contracts.Reports;
using BpBastion.Infrastructure.Messaging;
using BpBastion.Infrastructure.Reports;
using MassTransit;

// ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────
// TEMPORARY STUBS (S07a). They let the report saga run end to end before the real steps exist and are REPLACED in
// S07b by the T-SQL data collector (bp.usp_GetDoctorReportData), the PDF renderer and the report e-mail sender.
// They touch no data and no files: each waits ReportStubs:StepDelay and replies with a placeholder storage key.
// ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────
namespace BpBastion.Worker.Consumers.ReportStubs;

/// <summary>Section "ReportStubs" (Development drill switches for the temporary step stubs).</summary>
public sealed class ReportStubOptions
{
    public const string SectionName = "ReportStubs";

    /// <summary>Register the stubs at all. Off = steps are never answered (timeout drill).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Simulated work per step.</summary>
    public TimeSpan StepDelay { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary><c>collect</c>, <c>render</c> or <c>email</c>: that step always throws (fault drill). Development only.</summary>
    public string? FailStep { get; set; }

    public static ReportStubOptions Load(IConfiguration configuration, bool isDevelopment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var options = configuration.GetSection(SectionName).Get<ReportStubOptions>() ?? new ReportStubOptions();
        if (options.StepDelay < TimeSpan.Zero || options.StepDelay > TimeSpan.FromMinutes(30))
        {
            throw new InvalidOperationException("ReportStubs:StepDelay must be 00:00:00-00:30:00.");
        }

        if (options.FailStep is { Length: > 0 } step)
        {
            if (step is not (ReportSteps.Collect or ReportSteps.Render or ReportSteps.Email))
            {
                throw new InvalidOperationException("ReportStubs:FailStep must be 'collect', 'render' or 'email'.");
            }

            if (!isDevelopment)
            {
                throw new InvalidOperationException("ReportStubs:FailStep is a Development-only drill.");
            }
        }

        return options;
    }

    internal async Task RunStepAsync(string step, TimeProvider clock, CancellationToken cancellationToken)
    {
        await Task.Delay(StepDelay, clock, cancellationToken);
        if (string.Equals(FailStep, step, StringComparison.Ordinal))
        {
            throw new SimulatedReportStepException(step);
        }
    }
}

/// <summary>Thrown by a stub when <see cref="ReportStubOptions.FailStep"/> names its step.</summary>
public sealed class SimulatedReportStepException(string step)
    : Exception($"Simulated failure of report step '{step}' (ReportStubs:FailStep).");

/// <summary>TEMPORARY (S07a): stands in for the T-SQL data collector.</summary>
public sealed class CollectReportDataStubConsumer(ReportStubOptions options, TimeProvider clock) : IConsumer<CollectReportData>
{
    public async Task Consume(ConsumeContext<CollectReportData> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        await options.RunStepAsync(ReportSteps.Collect, clock, context.CancellationToken);
        var m = context.Message;
        await context.Publish(new ReportDataCollected(m.ReportId, m.UserId, $"stub/{m.ReportId:N}/data.json"));
    }
}

/// <summary>TEMPORARY (S07a): stands in for the PDF renderer.</summary>
public sealed class RenderReportPdfStubConsumer(ReportStubOptions options, TimeProvider clock) : IConsumer<RenderReportPdf>
{
    public async Task Consume(ConsumeContext<RenderReportPdf> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        await options.RunStepAsync(ReportSteps.Render, clock, context.CancellationToken);
        var m = context.Message;
        await context.Publish(new ReportPdfRendered(m.ReportId, m.UserId, $"stub/{m.ReportId:N}/report.pdf"));
    }
}

/// <summary>TEMPORARY (S07a): stands in for the report e-mail sender. Sends nothing.</summary>
public sealed class SendReportEmailStubConsumer(ReportStubOptions options, TimeProvider clock) : IConsumer<SendReportEmail>
{
    public async Task Consume(ConsumeContext<SendReportEmail> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        await options.RunStepAsync(ReportSteps.Email, clock, context.CancellationToken);
        var m = context.Message;
        await context.Publish(new ReportEmailSent(m.ReportId, m.UserId));
    }
}

/// <summary>
/// Step queues (spec 5.5): <c>report-collect</c>, <c>report-render</c> (concurrency 2, spec), <c>report-email</c>.
/// Same pipeline as every consumer, with the report step redelivery intervals so a fault lands before the saga
/// timeout. These definitions stay when S07b swaps the consumers.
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

public sealed class CollectReportDataStubDefinition(MessagingOptions messaging, ReportOptions reports)
    : ReportStepDefinition<CollectReportDataStubConsumer>(messaging, reports, QueueNames.ReportCollect, prefetch: 8, concurrency: 4);

public sealed class RenderReportPdfStubDefinition(MessagingOptions messaging, ReportOptions reports)
    : ReportStepDefinition<RenderReportPdfStubConsumer>(messaging, reports, QueueNames.ReportRender, prefetch: 2, concurrency: 2);

public sealed class SendReportEmailStubDefinition(MessagingOptions messaging, ReportOptions reports)
    : ReportStepDefinition<SendReportEmailStubConsumer>(messaging, reports, QueueNames.ReportEmail, prefetch: 8, concurrency: 2);
