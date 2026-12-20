using System.Globalization;

namespace BpBastion.Domain.Analysis;

/// <summary>
/// Shared flow of the ML.NET detectors: build the daily mean series (gap policy in <see cref="DailyMeanSeries"/>),
/// check BR-9 against the days actually usable, score the whole series, and turn alerts after the warm-up that fall
/// on measured days into anomalies. The scorer sees the same series whatever the evaluated range, so a finding is
/// the same however often and from wherever the analysis runs (BR-13).
/// </summary>
public abstract class MlStreamDetector(MlDetectionOptions options) : IAnomalyDetector
{
    public abstract DetectorId Id { get; }

    public MinimumData MinimumData { get; } = new(options.TrainingWindowDays, DataUnit.Days);

    protected MlDetectionOptions Options { get; } = options;

    public DetectionOutcome Detect(DetectionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!MinimumData.IsMetBy(context))
        {
            return new DetectionOutcome.InsufficientData(MinimumData, MinimumData.AvailableIn(context));
        }

        // BR-9 on the data actually usable: a segment shorter than the training window can never be flagged, so the
        // detector is insufficient unless at least one segment reaches it.
        var segments = DailyMeanSeries.Build(context.Sessions, Options.MaxGapDays);
        var longest = segments.Count == 0 ? 0 : segments.Max(s => s.MeasuredDays);
        if (longest < Options.TrainingWindowDays)
        {
            return new DetectionOutcome.InsufficientData(MinimumData, longest);
        }

        var lastMeasured = context.Sessions
            .GroupBy(s => s.LocalDate)
            .ToDictionary(g => g.Key, g => g.Max(s => s.LastMeasuredAtUtc));

        var anomalies = new List<Anomaly>();
        foreach (var segment in segments.Where(s => s.MeasuredDays >= Options.TrainingWindowDays))
        {
            AddFindings(segment, segments.Count, lastMeasured, anomalies);
        }

        return new DetectionOutcome.Completed(anomalies);
    }

    private void AddFindings(
        DailySegment segment,
        int segmentCount,
        Dictionary<DateOnly, DateTimeOffset> lastMeasured,
        List<Anomaly> anomalies)
    {
        var values = segment.Points.Select(p => p.Systolic).ToArray();
        var scores = Score(values);
        if (scores.Count != values.Length)
        {
            throw new InvalidOperationException("The scorer must return one score per point.");
        }

        // The first TrainingWindowDays points of a segment only fill the history; they are never flagged.
        for (var i = Options.TrainingWindowDays; i < values.Length; i++)
        {
            var point = segment.Points[i];
            if (!scores[i].IsAlert || point.Interpolated)
            {
                continue;
            }

            var historyStart = Math.Max(0, i - HistoryLength);
            var interpolatedInHistory = segment.Points.Skip(historyStart).Take(i - historyStart + 1).Count(p => p.Interpolated);
            var evidence = new Dictionary<string, decimal>
            {
                ["dailyMeanSystolic"] = Round(point.Systolic, 2),
                ["score"] = Round(scores[i].Score, 4),
                ["pValue"] = Round(scores[i].PValue, 6),
                ["confidence"] = (decimal)Confidence,
                ["historyLength"] = HistoryLength,
                ["trainingDays"] = Options.TrainingWindowDays,
                ["segmentDays"] = values.Length,
                ["segments"] = segmentCount,
                ["interpolatedDaysInSegment"] = segment.InterpolatedDays,
                ["interpolatedDaysInHistory"] = interpolatedInHistory,
            };
            AddEvidence(evidence, values, i);
            anomalies.Add(new Anomaly(
                Id,
                Type,
                AnomalySeverity.Info,
                lastMeasured[point.Date],
                new DataWindow(point.Date, point.Date),
                Explain(point.Date),
                evidence));
        }
    }

    protected abstract AnomalyType Type { get; }

    protected abstract double Confidence { get; }

    /// <summary>Length of the history window the scorer judges a point against.</summary>
    protected abstract int HistoryLength { get; }

    protected abstract IReadOnlyList<StreamScore> Score(double[] values);

    protected abstract string Explain(DateOnly day);

    /// <summary>Detector-specific numbers added to the evidence of the finding at <paramref name="index"/>.</summary>
    protected virtual void AddEvidence(Dictionary<string, decimal> evidence, double[] values, int index)
    {
    }

    protected static decimal Round(double value, int digits) =>
        Math.Round(double.IsFinite(value) ? (decimal)value : 0m, digits, MidpointRounding.AwayFromZero);

    protected static string Format(double value) => value.ToString("0.0", new NumberFormatInfo { NumberDecimalSeparator = "," });
}

/// <summary>
/// <c>mlnet-spike</c>: ML.NET <c>DetectIidSpike</c> on the daily mean systolic series, upward spikes only. IID instead
/// of SSA because its verdict depends only on the preceding p-value history, so it does not change when the loaded
/// window starts on another day (ADR 0025 compares both). Reported as Info: the rule detectors carry the clinical
/// severity, the ML findings are advisory.
/// </summary>
public sealed class MlSpikeDetector(MlDetectionOptions options, IStreamScorer scorer) : MlStreamDetector(options)
{
    public static readonly DetectorId DetectorIdValue = new("mlnet-spike");

    public override DetectorId Id => DetectorIdValue;

    protected override AnomalyType Type => AnomalyType.Spike;

    protected override double Confidence => Options.Spike.Confidence;

    protected override int HistoryLength => Options.Spike.PValueHistoryLength;

    protected override IReadOnlyList<StreamScore> Score(double[] values) =>
        scorer.DetectSpikes(values, Options.Spike.Confidence, Options.Spike.PValueHistoryLength);

    protected override string Explain(DateOnly day) =>
        $"Dzienna średnia skurczowa z {day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} jest nietypowo wysoka wobec "
        + $"poprzednich {HistoryLength.ToString(CultureInfo.InvariantCulture)} dni (wykrywacz ML.NET, pewność {Format(Confidence)}%).";
}

/// <summary>
/// <c>mlnet-changepoint</c>: ML.NET <c>DetectIidChangePoint</c> (martingale test) on the same series. It reports the
/// day the test crosses its threshold, which for a step is usually the first or second day on the new level; a lone
/// outlier can trigger it too, which is why the explanation says "possible".
/// </summary>
public sealed class MlChangePointDetector(MlDetectionOptions options, IStreamScorer scorer) : MlStreamDetector(options)
{
    public static readonly DetectorId DetectorIdValue = new("mlnet-changepoint");

    public override DetectorId Id => DetectorIdValue;

    protected override AnomalyType Type => AnomalyType.ChangePoint;

    protected override double Confidence => Options.ChangePoint.Confidence;

    protected override int HistoryLength => Options.ChangePoint.ChangeHistoryLength;

    protected override IReadOnlyList<StreamScore> Score(double[] values) =>
        scorer.DetectChangePoints(values, Options.ChangePoint.Confidence, Options.ChangePoint.ChangeHistoryLength);

    protected override void AddEvidence(Dictionary<string, decimal> evidence, double[] values, int index)
    {
        var from = Math.Max(0, index - HistoryLength);
        var previousMean = values.Skip(from).Take(index - from).Average();
        evidence["previousMean"] = Round(previousMean, 2);
        evidence["shift"] = Round(values[index] - previousMean, 2);
    }

    protected override string Explain(DateOnly day) =>
        $"Od {day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} dzienna średnia skurczowa odbiega od poziomu z "
        + $"poprzednich {HistoryLength.ToString(CultureInfo.InvariantCulture)} dni – możliwa zmiana poziomu "
        + $"(wykrywacz ML.NET, pewność {Format(Confidence)}%).";
}
