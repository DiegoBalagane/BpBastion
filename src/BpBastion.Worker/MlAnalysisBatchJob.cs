using BpBastion.Application.Analysis;
using BpBastion.Infrastructure.Observability;
using Quartz;

namespace BpBastion.Worker;

/// <summary>
/// The nightly ML.NET batch of spec 5.4.D: finds the eligible users with one query and queues one command per user on
/// <c>analysis-batch</c>. The detectors run in the consumer, not here, so one slow user never delays the others and a
/// failure is retried per user. Idempotent: running it twice only repeats idempotent analyses (BR-13).
/// </summary>
[DisallowConcurrentExecution]
public sealed partial class MlAnalysisBatchJob(EnqueueMlAnalysisBatchHandler handler, ILogger<MlAnalysisBatchJob> logger) : IJob
{
    public static readonly JobKey Key = new("ml-analysis-batch", "analysis");

    public async Task Execute(IJobExecutionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        using var activity = BpTelemetry.StartJob("ml-analysis-batch");
        var queued = await handler.HandleAsync(context.CancellationToken);
        LogQueued(logger, queued);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Nightly ML analysis queued for {Count} user(s).")]
    private static partial void LogQueued(ILogger logger, int count);
}
