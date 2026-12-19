namespace BpBastion.Domain.Analysis;

/// <summary>
/// N (default 3) consecutive recorded sessions whose BR-5 class is Elevated. The alert is raised once per run,
/// when the run reaches exactly N sessions: the session before the run must exist and not be Elevated. When that
/// session lies before the loaded window and older data exists (<see cref="DetectionContext.HistoryTruncated"/>),
/// the run's real start is unknown and nothing is raised, so a long run cannot re-alert as the window slides.
/// Consecutive means consecutive recorded sessions; days without data do not break a run.
/// </summary>
public sealed class ElevatedStreakDetector(ElevatedStreakOptions options) : IAnomalyDetector
{
    public static readonly DetectorId DetectorIdValue = new("elevated-streak");

    private readonly int _length = options.Length;

    public DetectorId Id => DetectorIdValue;

    public MinimumData MinimumData { get; } = new(options.Length, DataUnit.Sessions);

    public DetectionOutcome Detect(DetectionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!MinimumData.IsMetBy(context))
        {
            return new DetectionOutcome.InsufficientData(MinimumData, MinimumData.AvailableIn(context));
        }

        var sessions = context.Sessions;
        var elevated = new bool[sessions.Count];
        for (var i = 0; i < sessions.Count; i++)
        {
            elevated[i] = BloodPressureClassifier.Classify(sessions[i].Average, context.Thresholds) == ReadingClassification.Elevated;
        }

        var anomalies = new List<Anomaly>();
        for (var end = _length - 1; end < sessions.Count; end++)
        {
            var start = end - _length + 1;
            if (!AllElevated(elevated, start, end) || !RunStartsAt(elevated, start, context.HistoryTruncated))
            {
                continue;
            }

            anomalies.Add(Build(context, sessions, start, end));
        }

        return new DetectionOutcome.Completed(anomalies);
    }

    private static bool AllElevated(bool[] elevated, int start, int end)
    {
        for (var i = start; i <= end; i++)
        {
            if (!elevated[i])
            {
                return false;
            }
        }

        return true;
    }

    private static bool RunStartsAt(bool[] elevated, int start, bool historyTruncated)
    {
        if (start == 0)
        {
            return !historyTruncated;
        }

        return !elevated[start - 1];
    }

    private Anomaly Build(DetectionContext context, IReadOnlyList<SessionSnapshot> sessions, int start, int end)
    {
        var run = new List<SessionSnapshot>(_length);
        for (var i = start; i <= end; i++)
        {
            run.Add(sessions[i]);
        }

        var first = run[0];
        var last = run[^1];
        var thresholds = context.Thresholds;
        var evidence = new Dictionary<string, decimal>
        {
            ["sessions"] = _length,
            ["meanSystolic"] = Math.Round(run.Average(s => s.Average.Systolic), 2),
            ["meanDiastolic"] = Math.Round(run.Average(s => s.Average.Diastolic), 2),
            ["elevatedSystolicFrom"] = thresholds.ElevatedSystolicFrom,
            ["elevatedDiastolicFrom"] = thresholds.ElevatedDiastolicFrom,
        };

        return new Anomaly(
            Id,
            AnomalyType.ElevatedStreak,
            AnomalySeverity.Warning,
            last.LastMeasuredAtUtc,
            new DataWindow(first.LocalDate, last.LocalDate),
            AnomalyTemplates.ElevatedStreak(
                _length,
                first.LocalDate,
                last.LocalDate,
                thresholds.ElevatedSystolicFrom,
                thresholds.ElevatedDiastolicFrom),
            evidence,
            AnomalyTemplates.SlotKey(first.Slot));
    }
}
