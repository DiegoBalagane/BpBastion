using BpBastion.Application.Abstractions;
using BpBastion.Contracts.Reports;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace BpBastion.Infrastructure.Reports;

/// <summary>
/// <c>ReportGenerationSaga</c> (spec 5.4.B, ADR 0022):
/// Initial → Collecting → Rendering → Delivering → Completed; a <c>Fault&lt;T&gt;</c> of the running step or the
/// timeout → Failed. Correlation id = report id. No compensation: every step only produces derived artefacts.
/// </summary>
/// <remarks>
/// Time comes from <see cref="TimeProvider"/> and the timeout from the message scheduler, so the MassTransit test
/// harness can drive every path without a real clock. Completed and Failed are kept (not finalized) because the
/// Api reads them; late or duplicate messages in those states are ignored explicitly.
/// </remarks>
public sealed partial class ReportGenerationStateMachine : MassTransitStateMachine<ReportSagaState>
{
    private const int MaxDetailLength = 200;

    private readonly TimeProvider _clock;
    private readonly ILogger<ReportGenerationStateMachine> _logger;
    private readonly IBpMetrics _metrics;

    public ReportGenerationStateMachine(ReportOptions options, TimeProvider clock, IBpMetrics metrics, ILogger<ReportGenerationStateMachine> logger)
    {
        _metrics = metrics ?? throw new ArgumentNullException(nameof(metrics));
        ArgumentNullException.ThrowIfNull(options);
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        InstanceState(x => x.CurrentState);

        // The Api always inserts the row first; any other message for an unknown report (erased account, purged
        // row) is discarded instead of faulting.
        Event(() => Requested, e => e.CorrelateById(c => c.Message.ReportId));
        Event(() => DataCollected, e => { e.CorrelateById(c => c.Message.ReportId); e.OnMissingInstance(m => m.Discard()); });
        Event(() => PdfRendered, e => { e.CorrelateById(c => c.Message.ReportId); e.OnMissingInstance(m => m.Discard()); });
        Event(() => EmailSent, e => { e.CorrelateById(c => c.Message.ReportId); e.OnMissingInstance(m => m.Discard()); });
        Event(() => CollectFaulted, e => { e.CorrelateById(c => c.Message.Message.ReportId); e.OnMissingInstance(m => m.Discard()); });
        Event(() => RenderFaulted, e => { e.CorrelateById(c => c.Message.Message.ReportId); e.OnMissingInstance(m => m.Discard()); });
        Event(() => EmailFaulted, e => { e.CorrelateById(c => c.Message.Message.ReportId); e.OnMissingInstance(m => m.Discard()); });

        Schedule(() => Timeout, x => x.TimeoutTokenId, s =>
        {
            s.Delay = options.SagaTimeout;
            s.Received = r =>
            {
                r.CorrelateById(c => c.Message.ReportId);
                r.OnMissingInstance(m => m.Discard());
            };
        });

        Initially(
            When(Requested)
                .IfElse(
                    c => c.Saga.UserId == Guid.Empty,

                    // A request event is an initiating event, so MassTransit creates an instance when the row is
                    // missing; without the Api's row (erased in the meantime) the new instance is dropped unsaved.
                    unknown => unknown.Finalize(),
                    start => start
                        .Then(c => c.Saga.UpdatedAtUtc = _clock.GetUtcNow())
                        .Schedule(Timeout, c => new ReportGenerationTimedOut(c.Saga.CorrelationId, c.Saga.UserId))
                        .Publish(c => new CollectReportData(c.Saga.CorrelationId, c.Saga.UserId, c.Saga.RangeFrom, c.Saga.RangeTo))
                        .TransitionTo(Collecting)));

        During(
            Collecting,
            When(DataCollected)
                .Then(c => Touch(c.Saga).DataKey = c.Message.DataKey)
                .Publish(c => new RenderReportPdf(c.Saga.CorrelationId, c.Saga.UserId, c.Message.DataKey))
                .TransitionTo(Rendering),
            FailOnFault(CollectFaulted, ReportSteps.Collect),
            Ignore(Requested));

        During(
            Rendering,
            When(PdfRendered)
                .Then(c => Touch(c.Saga).PdfKey = c.Message.PdfKey)
                .Publish(c => new SendReportEmail(c.Saga.CorrelationId, c.Saga.UserId, c.Message.PdfKey))
                .TransitionTo(Delivering),
            FailOnFault(RenderFaulted, ReportSteps.Render),
            Ignore(Requested),
            Ignore(DataCollected),
            Ignore(CollectFaulted));

        During(
            Delivering,
            When(EmailSent)
                .Then(c =>
                {
                    Touch(c.Saga).CompletedAtUtc = c.Saga.UpdatedAtUtc;
                    _metrics.ReportCompleted(c.Saga.UpdatedAtUtc - c.Saga.RequestedAtUtc);
                    LogCompleted(_logger, c.Saga.CorrelationId);
                })
                .Unschedule(Timeout)
                .TransitionTo(Completed),
            FailOnFault(EmailFaulted, ReportSteps.Email),
            Ignore(Requested),
            Ignore(DataCollected),
            Ignore(CollectFaulted),
            Ignore(PdfRendered),
            Ignore(RenderFaulted));

        During(
            Collecting,
            Rendering,
            Delivering,
            When(Timeout.Received)
                .Then(c => MarkFailed(c.Saga, ReportFailureCodes.TimedOut, StepOf(c.Saga.CurrentState), detail: null))
                .Publish(c => FailedEvent(c.Saga))
                .TransitionTo(Failed));

        // Terminal states are kept for the Api; anything arriving later is a duplicate or a straggler.
        During(
            Completed,
            Failed,
            Ignore(Requested),
            Ignore(DataCollected),
            Ignore(PdfRendered),
            Ignore(EmailSent),
            Ignore(CollectFaulted),
            Ignore(RenderFaulted),
            Ignore(EmailFaulted),
            Ignore(Timeout.Received));

        SetCompletedWhenFinalized();
    }

    public State Collecting { get; private set; } = null!;

    public State Rendering { get; private set; } = null!;

    public State Delivering { get; private set; } = null!;

    public State Completed { get; private set; } = null!;

    public State Failed { get; private set; } = null!;

    public Event<RequestDoctorReport> Requested { get; private set; } = null!;

    public Event<ReportDataCollected> DataCollected { get; private set; } = null!;

    public Event<ReportPdfRendered> PdfRendered { get; private set; } = null!;

    public Event<ReportEmailSent> EmailSent { get; private set; } = null!;

    public Event<Fault<CollectReportData>> CollectFaulted { get; private set; } = null!;

    public Event<Fault<RenderReportPdf>> RenderFaulted { get; private set; } = null!;

    public Event<Fault<SendReportEmail>> EmailFaulted { get; private set; } = null!;

    public Schedule<ReportSagaState, ReportGenerationTimedOut> Timeout { get; private set; } = null!;

    private EventActivityBinder<ReportSagaState, Fault<TStep>> FailOnFault<TStep>(Event<Fault<TStep>> fault, string step)
        where TStep : class =>
        When(fault)
            .Then(c => MarkFailed(c.Saga, ReportFailureCodes.StepFaulted, step, c.Message.Exceptions.FirstOrDefault()?.ExceptionType))
            .Unschedule(Timeout)
            .Publish(c => FailedEvent(c.Saga))
            .TransitionTo(Failed);

    private ReportSagaState Touch(ReportSagaState saga)
    {
        saga.UpdatedAtUtc = _clock.GetUtcNow();
        return saga;
    }

    private void MarkFailed(ReportSagaState saga, string code, string step, string? detail)
    {
        Touch(saga);
        saga.FailedAtUtc = saga.UpdatedAtUtc;
        saga.FailureCode = code;
        saga.FailedStep = step;
        saga.FailureDetail = detail is { Length: > MaxDetailLength } ? detail[..MaxDetailLength] : detail;
        _metrics.ReportFailed(code, step);
        LogFailed(_logger, saga.CorrelationId, code, step);
    }

    private static ReportGenerationFailed FailedEvent(ReportSagaState saga) =>
        new(saga.CorrelationId, saga.UserId, saga.FailureCode!, saga.FailedStep!);

    private static string StepOf(string state) => state switch
    {
        ReportStates.Collecting => ReportSteps.Collect,
        ReportStates.Rendering => ReportSteps.Render,
        _ => ReportSteps.Email,
    };

    [LoggerMessage(Level = LogLevel.Information, Message = "Report {ReportId} completed.")]
    private static partial void LogCompleted(ILogger logger, Guid reportId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Report {ReportId} failed: {FailureCode} in step {Step}.")]
    private static partial void LogFailed(ILogger logger, Guid reportId, string failureCode, string step);
}
