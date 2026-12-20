using BpBastion.Application.Statistics;
using BpBastion.Domain.Analysis;
using BpBastion.Domain.Common;

namespace BpBastion.Application.Analysis;

/// <summary>One stored row group: alerts of one detector and severity whose window ends on <see cref="Day"/>.</summary>
public sealed record AlertDayFlag(DateOnly Day, DetectorId Detector, AnomalySeverity Severity, int Alerts);

/// <summary>What one detector said about one day: the highest severity and how many alerts ended that day.</summary>
public sealed record DetectorDayCell(AnomalySeverity Severity, int Alerts);

/// <summary>One flagged day: the detectors that flagged it. Days nobody flagged are omitted.</summary>
public sealed record ComparisonDay(DateOnly Date, IReadOnlyDictionary<string, DetectorDayCell> Detectors);

/// <summary>Per-detector totals over the requested range.</summary>
public sealed record DetectorTotals(string DetectorId, int DaysFlagged, int Alerts);

/// <summary>
/// Spec 3.3 comparison: which detectors flagged which days. A day is the last day of an alert's window; withdrawn
/// (Superseded) alerts are excluded. <see cref="Detectors"/> lists the columns (fixed order, then any other id found).
/// </summary>
public sealed record DetectorComparisonView(
    DateOnly From,
    DateOnly To,
    IReadOnlyList<string> Detectors,
    IReadOnlyList<DetectorTotals> Totals,
    IReadOnlyList<ComparisonDay> Days);

/// <summary>Spec 3.3: the detector comparison matrix, from one query over <c>bp.Alert</c>.</summary>
public sealed class GetDetectorComparisonHandler(IAlertRepository alerts, StatsLimits limits)
{
    // Detectors that raise alerts. missing-slot (BR-12) sends reminders instead of alerts, so it has no column.
    private static readonly string[] KnownDetectors =
    [
        CriticalThresholdDetector.DetectorIdValue.Value,
        ElevatedStreakDetector.DetectorIdValue.Value,
        JumpVsBaselineDetector.DetectorIdValue.Value,
        MlSpikeDetector.DetectorIdValue.Value,
        MlChangePointDetector.DetectorIdValue.Value,
    ];

    public async Task<Result<DetectorComparisonView>> HandleAsync(
        UserId userId,
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken)
    {
        var error = StatsErrors.Validate(from, to, limits);
        if (error is not null)
        {
            return error;
        }

        var flags = await alerts.ListDayFlagsAsync(userId, from, to, cancellationToken);

        var columns = KnownDetectors.ToList();
        foreach (var id in flags.Select(f => f.Detector.Value).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            if (!columns.Contains(id, StringComparer.Ordinal))
            {
                columns.Add(id);
            }
        }

        var days = flags
            .GroupBy(f => f.Day)
            .OrderBy(g => g.Key)
            .Select(g => new ComparisonDay(
                g.Key,
                g.GroupBy(f => f.Detector.Value, StringComparer.Ordinal)
                    .ToDictionary(
                        d => d.Key,
                        d => new DetectorDayCell(d.Max(f => f.Severity), d.Sum(f => f.Alerts)),
                        StringComparer.Ordinal)))
            .ToList();

        var totals = columns
            .Select(id => new DetectorTotals(
                id,
                days.Count(d => d.Detectors.ContainsKey(id)),
                days.Sum(d => d.Detectors.TryGetValue(id, out var cell) ? cell.Alerts : 0)))
            .ToList();

        return new DetectorComparisonView(from, to, columns, totals, days);
    }
}
