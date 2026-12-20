using BpBastion.Application.Abstractions;
using BpBastion.Application.Analysis;
using BpBastion.Domain.Analysis;
using BpBastion.Domain.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BpBastion.Infrastructure.Persistence;

internal sealed partial class AlertRepository(BpDbContext db, IBpMetrics metrics, ILogger<AlertRepository> logger) : IAlertRepository
{
    // SQL Server: 2601 = unique index violation, 2627 = unique/primary key constraint violation.
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;

    public Task<Alert?> GetByUserAndIdAsync(UserId userId, AlertId id, CancellationToken cancellationToken) =>
        db.Alerts.FirstOrDefaultAsync(a => a.Id == id && a.UserId == userId, cancellationToken);

    public async Task<IReadOnlyList<AlertView>> ListAsync(
        UserId userId,
        AlertStatus? status,
        int limit,
        CancellationToken cancellationToken)
    {
        var query = db.Alerts.AsNoTracking().Where(a => a.UserId == userId);
        if (status is { } wanted)
        {
            query = query.Where(a => a.Status == wanted);
        }

        var alerts = await query
            .OrderByDescending(a => a.OccurredAtUtc)
            .ThenByDescending(a => a.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);
        return [.. alerts.Select(AlertView.From)];
    }

    public async Task<IReadOnlyList<AlertDayFlag>> ListDayFlagsAsync(
        UserId userId,
        DateOnly rangeStart,
        DateOnly rangeEnd,
        CancellationToken cancellationToken)
    {
        var rows = await db.Alerts.AsNoTracking()
            .Where(a => a.UserId == userId
                && a.WindowTo >= rangeStart
                && a.WindowTo <= rangeEnd
                && a.Status != AlertStatus.Superseded)
            .GroupBy(a => new { a.WindowTo, a.DetectorId, a.Severity })
            .Select(g => new { g.Key.WindowTo, g.Key.DetectorId, g.Key.Severity, Count = g.Count() })
            .ToListAsync(cancellationToken);
        return [.. rows.Select(r => new AlertDayFlag(r.WindowTo, r.DetectorId, r.Severity, r.Count))];
    }

    public async Task<(int Superseded, int Reopened)> ReconcileAsync(
        UserId userId,
        DateOnly rangeStart,
        DateOnly rangeEnd,
        IReadOnlyCollection<DetectorId> evaluated,
        IReadOnlyCollection<string> foundKeys,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(evaluated);
        ArgumentNullException.ThrowIfNull(foundKeys);
        if (evaluated.Count == 0)
        {
            return (0, 0);
        }

        var detectors = evaluated.ToList();
        var keys = foundKeys.ToList();
        var inRange = db.Alerts.Where(a => a.UserId == userId
            && a.WindowTo >= rangeStart
            && a.WindowTo <= rangeEnd
            && detectors.Contains(a.DetectorId));

        // Set-based and scoped to the user; Acknowledged alerts are left alone on purpose.
        var superseded = await inRange
            .Where(a => a.Status == AlertStatus.Open && !keys.Contains(a.DedupKey))
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, AlertStatus.Superseded), cancellationToken);
        var reopened = await inRange
            .Where(a => a.Status == AlertStatus.Superseded && keys.Contains(a.DedupKey))
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, AlertStatus.Open), cancellationToken);

        if (superseded + reopened > 0)
        {
            LogReconciled(logger, superseded, reopened, userId.Value);
        }

        return (superseded, reopened);
    }

    public async Task<int> AddNewAsync(IReadOnlyList<Alert> alerts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(alerts);
        if (alerts.Count == 0)
        {
            return 0;
        }

        // One lookup of the keys that exist (the window is bounded, so is the key list), then one insert batch.
        var userId = alerts[0].UserId;
        var keys = alerts.Select(a => a.DedupKey).Distinct(StringComparer.Ordinal).ToList();
        var existing = await db.Alerts.AsNoTracking()
            .Where(a => a.UserId == userId && keys.Contains(a.DedupKey))
            .Select(a => a.DedupKey)
            .ToListAsync(cancellationToken);
        var known = existing.ToHashSet(StringComparer.Ordinal);
        var fresh = alerts.Where(a => known.Add(a.DedupKey)).ToList();
        if (fresh.Count == 0)
        {
            return 0;
        }

        var stored = await TryInsertAsync(fresh, cancellationToken);
        LogRaised(logger, stored, userId.Value);
        return stored;
    }

    private async Task<int> TryInsertAsync(List<Alert> fresh, CancellationToken cancellationToken)
    {
        db.Alerts.AddRange(fresh);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            fresh.ForEach(CountDetected);
            return fresh.Count;
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            // A concurrent analysis stored one of these between the lookup and the insert (BR-13): detach this
            // batch and insert the alerts one by one, ignoring those that already exist.
            foreach (var alert in fresh)
            {
                db.Entry(alert).State = EntityState.Detached;
            }
        }

        var stored = 0;
        foreach (var alert in fresh)
        {
            db.Alerts.Add(alert);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                CountDetected(alert);
                stored++;
            }
            catch (DbUpdateException ex) when (IsUniqueViolation(ex))
            {
                db.Entry(alert).State = EntityState.Detached;
            }
        }

        return stored;
    }

    // Detector ids and severities are fixed sets, so these two labels are bounded.
    private void CountDetected(Alert alert) =>
        metrics.AnomalyDetected(alert.DetectorId.Value, alert.Severity.ToString().ToLowerInvariant());

    private static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation };

    // Counts and the user id only: an alert's evidence is health data and never reaches a log line.
    [LoggerMessage(Level = LogLevel.Information, Message = "Superseded {Superseded} and reopened {Reopened} alert(s) for user {UserId}.")]
    private static partial void LogReconciled(ILogger logger, int superseded, int reopened, Guid userId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Stored {Count} new alert(s) for user {UserId}.")]
    private static partial void LogRaised(ILogger logger, int count, Guid userId);
}
