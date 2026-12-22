using BpBastion.Application.Retention;
using BpBastion.Infrastructure.Observability;
using Quartz;

namespace BpBastion.Worker;

/// <summary>Deletes expired report files, report rows and reminder keys once a day (ADR 0038). Idempotent.</summary>
[DisallowConcurrentExecution]
public sealed partial class RetentionJob(ApplyRetentionHandler handler, ILogger<RetentionJob> logger) : IJob
{
    public static readonly JobKey Key = new("retention", "retention");

    public async Task Execute(IJobExecutionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        using var activity = BpTelemetry.StartJob("retention");
        var summary = await handler.HandleAsync(context.CancellationToken);
        LogApplied(logger, summary.Reports, summary.Reminders);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Retention deleted {Reports} report(s) and {Reminders} reminder key(s).")]
    private static partial void LogApplied(ILogger logger, int reports, int reminders);
}
