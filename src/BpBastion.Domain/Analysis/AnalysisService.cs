using BpBastion.Domain.Common;

namespace BpBastion.Domain.Analysis;

/// <summary>A detector that was not run because the window held less than its BR-9 minimum.</summary>
public sealed record DetectorSkip(DetectorId DetectorId, MinimumData Required, int Available);

/// <param name="Evaluated">Detectors that ran to completion; only they can say that a finding is gone.</param>
public sealed record AnalysisResult(
    IReadOnlyList<Anomaly> Anomalies,
    IReadOnlyList<DetectorSkip> Skipped,
    IReadOnlyList<DetectorId> Evaluated);

/// <summary>
/// Domain service (spec 5.3): loads one bounded window of a user's history through <see cref="IMeasurementHistory"/>
/// (a single read, never per session), runs the synchronous detectors and returns the findings about sessions in
/// the requested date range. Detectors see <see cref="AnalysisOptions.ContextDays"/> of earlier data so baselines
/// and streak starts are the same however often and from wherever the analysis is triggered; together with the
/// dedup key this makes re-analysis idempotent (BR-13).
/// </summary>
public sealed class AnalysisService
{
    /// <summary>Upper bound of the evaluated range, so one call cannot load an unbounded history.</summary>
    public const int MaxRangeDays = 400;

    private readonly IMeasurementHistory _history;
    private readonly IReadOnlyList<IAnomalyDetector> _detectors;
    private readonly int _contextDays;
    private readonly TimeProvider _clock;

    /// <summary>The synchronous rule detectors: the context is the rule options' <see cref="AnalysisOptions.ContextDays"/>.</summary>
    public AnalysisService(
        IMeasurementHistory history,
        IEnumerable<IAnomalyDetector> detectors,
        AnalysisOptions options,
        TimeProvider clock)
        : this(history, detectors, ContextDaysOf(options), clock)
    {
    }

    /// <summary>A service whose detectors need <paramref name="contextDays"/> of history before the range (the ML.NET batch).</summary>
    public AnalysisService(
        IMeasurementHistory history,
        IEnumerable<IAnomalyDetector> detectors,
        int contextDays,
        TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(detectors);
        ArgumentOutOfRangeException.ThrowIfNegative(contextDays);
        ArgumentNullException.ThrowIfNull(clock);
        _history = history;
        _detectors = [.. detectors];
        _contextDays = contextDays;
        _clock = clock;
    }

    public async Task<AnalysisResult> AnalyzeAsync(
        UserId userId,
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken)
    {
        if (userId.IsEmpty)
        {
            throw new ArgumentException("User id must not be empty.", nameof(userId));
        }

        if (to < from || to.DayNumber - from.DayNumber + 1 > MaxRangeDays)
        {
            throw new ArgumentOutOfRangeException(nameof(to), $"The range must be ordered and at most {MaxRangeDays} days.");
        }

        var window = await _history.LoadAsync(userId, from.AddDays(-_contextDays), to, cancellationToken);
        var context = new DetectionContext(userId, window.Sessions, window.Thresholds, _clock.GetUtcNow(), window.HasEarlierData);

        var anomalies = new List<Anomaly>();
        var skipped = new List<DetectorSkip>();
        var evaluated = new List<DetectorId>();
        foreach (var detector in _detectors)
        {
            // BR-9: checked here as well, so a detector cannot report below its own declared minimum.
            if (!detector.MinimumData.IsMetBy(context))
            {
                skipped.Add(new DetectorSkip(detector.Id, detector.MinimumData, detector.MinimumData.AvailableIn(context)));
                continue;
            }

            switch (detector.Detect(context))
            {
                case DetectionOutcome.Completed completed:
                    evaluated.Add(detector.Id);
                    anomalies.AddRange(completed.Anomalies.Where(a => a.Window.To >= from && a.Window.To <= to));
                    break;
                case DetectionOutcome.InsufficientData insufficient:
                    skipped.Add(new DetectorSkip(detector.Id, insufficient.Required, insufficient.Available));
                    break;
            }
        }

        return new AnalysisResult(anomalies, skipped, evaluated);
    }

    private static int ContextDaysOf(AnalysisOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options.ContextDays;
    }
}
