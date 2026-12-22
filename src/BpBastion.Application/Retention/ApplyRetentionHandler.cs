using System.Globalization;
using BpBastion.Application.Reports;

namespace BpBastion.Application.Retention;

/// <summary>Counts only: nothing here is personal data.</summary>
public sealed record RetentionSummary(int Reports, int Reminders);

/// <summary>
/// Deletes what has outlived its retention period (ADR 0038). Files go before rows: after a crash the row is still
/// there and the next run finishes the job, while a row deleted first would leave a file nobody knows about.
/// </summary>
public sealed class ApplyRetentionHandler(IRetentionStore store, IReportStorage storage, RetentionOptions options, TimeProvider clock)
{
    public async Task<RetentionSummary> HandleAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var reports = options.ReportDays == 0
            ? 0
            : await DeleteReportsAsync(now.AddDays(-options.ReportDays), cancellationToken);
        var reminders = options.ReminderSentDays == 0
            ? 0
            : await store.DeleteRemindersSentBeforeAsync(now.AddDays(-options.ReminderSentDays), cancellationToken);
        return new RetentionSummary(reports, reminders);
    }

    private async Task<int> DeleteReportsAsync(DateTimeOffset cutoff, CancellationToken cancellationToken)
    {
        var total = 0;
        while (true)
        {
            var batch = await store.FindExpiredReportsAsync(cutoff, options.BatchSize, cancellationToken);
            if (batch.Count == 0)
            {
                return total;
            }

            foreach (var report in batch)
            {
                // The storage key of a report is its id; a failed report may also have left its data snapshot.
                var key = report.ReportId.ToString("N", CultureInfo.InvariantCulture);
                await storage.DeleteAsync(report.UserId, key, ReportArtifact.Pdf, cancellationToken);
                await storage.DeleteAsync(report.UserId, key, ReportArtifact.Data, cancellationToken);
            }

            var deleted = await store.DeleteReportsAsync([.. batch.Select(r => r.ReportId)], cancellationToken);
            total += deleted;
            if (batch.Count < options.BatchSize || deleted == 0)
            {
                return total;
            }
        }
    }
}
