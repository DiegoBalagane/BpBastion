using BpBastion.Application.Reminders;
using BpBastion.Infrastructure.Observability;
using Quartz;

namespace BpBastion.Worker;

/// <summary>
/// The minute job of spec 5.4.C. All the work is idempotent state-based evaluation ("which slots are overdue right
/// now and not yet reminded"), so the job holds no state of its own (ADR 0024).
/// <see cref="DisallowConcurrentExecutionAttribute"/>: with the clustered store no two scans overlap, even across
/// Worker instances, so a slow scan is never started a second time on top of itself.
/// </summary>
[DisallowConcurrentExecution]
public sealed partial class MissingSlotReminderJob(DispatchSlotRemindersHandler handler, ILogger<MissingSlotReminderJob> logger) : IJob
{
    public static readonly JobKey Key = new("missing-slot-reminders", "reminders");

    public async Task Execute(IJobExecutionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        using var activity = BpTelemetry.StartJob("missing-slot-reminders");
        var result = await handler.HandleAsync(context.CancellationToken);

        foreach (var zone in result.UnmappedZones)
        {
            LogUnmappedZone(logger, zone);
        }

        if (result.Queued > 0)
        {
            LogQueued(logger, result.Queued);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Queued {Count} slot reminder(s).")]
    private static partial void LogQueued(ILogger logger, int count);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Time zone {ZoneId} has no Windows equivalent known to SQL Server; its users get no reminders until it is fixed.")]
    private static partial void LogUnmappedZone(ILogger logger, string zoneId);
}
