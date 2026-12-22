using BpBastion.Application.Retention;
using BpBastion.Domain.Common;
using BpBastion.Infrastructure.Persistence;
using BpBastion.Infrastructure.Reports;
using Microsoft.EntityFrameworkCore;

namespace BpBastion.Infrastructure.Retention;

/// <summary>
/// The one place that reads and deletes across users: a system job with no caller, so there is no user to filter by.
/// </summary>
internal sealed class RetentionStore(BpDbContext db) : IRetentionStore
{
    public async Task<IReadOnlyList<ExpiredReport>> FindExpiredReportsAsync(
        DateTimeOffset cutoff,
        int limit,
        CancellationToken cancellationToken)
    {
        var rows = await db.ReportSagas.AsNoTracking()
            .Where(s => (s.CurrentState == ReportStates.Completed || s.CurrentState == ReportStates.Failed)
                && s.UpdatedAtUtc < cutoff)
            .OrderBy(s => s.UpdatedAtUtc)
            .Take(limit)
            .Select(s => new { s.CorrelationId, s.UserId })
            .ToListAsync(cancellationToken);
        return [.. rows.Select(r => new ExpiredReport(r.CorrelationId, new UserId(r.UserId)))];
    }

    public Task<int> DeleteReportsAsync(IReadOnlyList<Guid> reportIds, CancellationToken cancellationToken) =>
        db.ReportSagas
            .Where(s => reportIds.Contains(s.CorrelationId))
            .ExecuteDeleteAsync(cancellationToken);

    public Task<int> DeleteRemindersSentBeforeAsync(DateTimeOffset cutoff, CancellationToken cancellationToken) =>
        db.Reminders
            .Where(r => r.CreatedAtUtc < cutoff)
            .ExecuteDeleteAsync(cancellationToken);
}
