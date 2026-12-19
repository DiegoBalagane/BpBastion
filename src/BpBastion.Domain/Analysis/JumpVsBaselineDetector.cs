namespace BpBastion.Domain.Analysis;

/// <summary>
/// z-score of a session's mean systolic pressure against the sessions recorded in the preceding
/// <see cref="JumpVsBaselineOptions.BaselineDays"/> days (all earlier sessions with a date within that span, up to
/// the session itself). A session is flagged when |z| ≥ threshold (spec: 2.5) and it differs from the baseline mean by
/// at least the minimum absolute deviation. A rise is a Warning, a drop is Info.
/// BR-9: needs the minimum number of sessions in the context and, per evaluated session, in its own baseline.
/// </summary>
public sealed class JumpVsBaselineDetector(JumpVsBaselineOptions options) : IAnomalyDetector
{
    public static readonly DetectorId DetectorIdValue = new("jump-vs-baseline");

    public DetectorId Id => DetectorIdValue;

    public MinimumData MinimumData { get; } = new(options.MinimumSessions, DataUnit.Sessions);

    public DetectionOutcome Detect(DetectionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!MinimumData.IsMetBy(context))
        {
            return new DetectionOutcome.InsufficientData(MinimumData, MinimumData.AvailableIn(context));
        }

        var sessions = context.Sessions;
        var systolic = sessions.Select(s => (double)s.Average.Systolic).ToArray();
        var anomalies = new List<Anomaly>();

        for (var i = 0; i < sessions.Count; i++)
        {
            var oldest = sessions[i].LocalDate.AddDays(-options.BaselineDays);
            var first = i;
            while (first > 0 && sessions[first - 1].LocalDate >= oldest)
            {
                first--;
            }

            var count = i - first;
            if (count < options.MinimumSessions)
            {
                continue;
            }

            var (mean, sd) = MeanAndSampleSd(systolic, first, i);
            var effectiveSd = Math.Max(sd, (double)options.MinimumStandardDeviation);
            var z = (systolic[i] - mean) / effectiveSd;
            if (Math.Abs(z) < (double)options.ZScoreThreshold
                || Math.Abs(systolic[i] - mean) < (double)options.MinimumAbsoluteDeviation)
            {
                continue;
            }

            anomalies.Add(Build(sessions[i], (decimal)z, (decimal)mean, (decimal)sd, count));
        }

        return new DetectionOutcome.Completed(anomalies);
    }

    private static (double Mean, double Sd) MeanAndSampleSd(double[] values, int start, int endExclusive)
    {
        var n = endExclusive - start;
        var sum = 0.0;
        for (var i = start; i < endExclusive; i++)
        {
            sum += values[i];
        }

        var mean = sum / n;
        var squares = 0.0;
        for (var i = start; i < endExclusive; i++)
        {
            squares += (values[i] - mean) * (values[i] - mean);
        }

        return (mean, Math.Sqrt(squares / (n - 1)));
    }

    private Anomaly Build(SessionSnapshot session, decimal z, decimal mean, decimal sd, int baselineSessions)
    {
        var roundedZ = Math.Round(z, 2);
        return new Anomaly(
            Id,
            AnomalyType.JumpVsBaseline,
            z > 0 ? AnomalySeverity.Warning : AnomalySeverity.Info,
            session.LastMeasuredAtUtc,
            new DataWindow(session.LocalDate, session.LocalDate),
            AnomalyTemplates.Jump(session.LocalDate, session.Slot, roundedZ, options.BaselineDays, options.ZScoreThreshold),
            new Dictionary<string, decimal>
            {
                ["systolic"] = Math.Round(session.Average.Systolic, 2),
                ["baselineMean"] = Math.Round(mean, 2),
                ["baselineSd"] = Math.Round(sd, 2),
                ["zScore"] = roundedZ,
                ["baselineSessions"] = baselineSessions,
                ["zThreshold"] = options.ZScoreThreshold,
            },
            AnomalyTemplates.SlotKey(session.Slot));
    }
}
