using BpBastion.Domain.Analysis;
using BpBastion.Domain.Measurements;
using static BpBastion.Domain.Tests.Analysis.SessionBuilder;

namespace BpBastion.Domain.Tests.Analysis;

/// <summary>Detector orchestration (warm-up, gaps, evidence) with a scripted scorer; the real scorer is tested in Detectors.Tests.</summary>
public class MlStreamDetectorTests
{
    private readonly MlDetectionOptions _options = new();

    private static List<SessionSnapshot> Days(int count) => MorningDays(count, i => 120 + (i % 3));

    [Fact]
    public void Detect_FewerDaysThanTheTrainingWindow_ReportsInsufficientData_BR9()
    {
        var detector = new MlSpikeDetector(_options, new ScriptedScorer(flagAt: [10]));

        var outcome = detector.Detect(Context(Days(29)));

        var insufficient = outcome.ShouldBeOfType<DetectionOutcome.InsufficientData>();
        insufficient.Required.ShouldBe(new MinimumData(30, DataUnit.Days));
        insufficient.Available.ShouldBe(29);
    }

    [Fact]
    public void Detect_ExactlyTheTrainingWindow_IsEnoughButCanNeverFlagAnything()
    {
        var scorer = new ScriptedScorer(flagAt: Enumerable.Range(0, 30));

        AnomaliesOf(new MlSpikeDetector(_options, scorer).Detect(Context(Days(30)))).ShouldBeEmpty();
    }

    [Fact]
    public void Detect_SeriesSplitByALongGap_WithNoSegmentLongEnough_IsInsufficientWithTheLongestSegment()
    {
        // 20 + 20 measured days separated by a 5-day gap (> MaxGapDays 3): 40 distinct days, but no segment reaches 30.
        var sessions = MorningDays(20, i => 120);
        sessions.AddRange(Enumerable.Range(0, 20).Select(i => Session(Start.AddDays(25 + i), Slot.Morning, (121, 80))));

        var outcome = new MlSpikeDetector(_options, new ScriptedScorer(flagAt: [])).Detect(Context(sessions));

        outcome.ShouldBeOfType<DetectionOutcome.InsufficientData>().Available.ShouldBe(20);
    }

    [Fact]
    public void Detect_ScorerFlagAfterWarmUp_BecomesAnInfoAnomalyOnThatDay()
    {
        var sessions = Days(40);
        var scorer = new ScriptedScorer(flagAt: [35], score: 12.5, pValue: 0.0004);

        var anomaly = AnomaliesOf(new MlSpikeDetector(_options, scorer).Detect(Context(sessions))).ShouldHaveSingleItem();

        anomaly.DetectorId.Value.ShouldBe("mlnet-spike");
        anomaly.Type.ShouldBe(AnomalyType.Spike);
        anomaly.Severity.ShouldBe(AnomalySeverity.Info);
        anomaly.Window.ShouldBe(new DataWindow(Start.AddDays(35), Start.AddDays(35)));
        anomaly.OccurredAtUtc.ShouldBe(sessions[35].LastMeasuredAtUtc);
        anomaly.Evidence["score"].ShouldBe(12.5m);
        anomaly.Evidence["pValue"].ShouldBe(0.0004m);
        anomaly.Evidence["confidence"].ShouldBe(99.9m);
        anomaly.Evidence["historyLength"].ShouldBe(21m);
        anomaly.Evidence["trainingDays"].ShouldBe(30m);
        anomaly.Evidence["segmentDays"].ShouldBe(40m);
        anomaly.Evidence["segments"].ShouldBe(1m);
        anomaly.Evidence["interpolatedDaysInSegment"].ShouldBe(0m);
        anomaly.Evidence["dailyMeanSystolic"].ShouldBe(sessions[35].Average.Systolic);
    }

    [Fact]
    public void Detect_FlagInsideTheWarmUp_IsIgnored()
    {
        var scorer = new ScriptedScorer(flagAt: [5, 29]);

        AnomaliesOf(new MlSpikeDetector(_options, scorer).Detect(Context(Days(40)))).ShouldBeEmpty();
    }

    [Fact]
    public void Detect_FlagOnAnInterpolatedDay_IsIgnored()
    {
        // Day 34 is missing (interpolated); the scorer flags it, but there was no measurement to report.
        var sessions = Days(40).Where(s => s.LocalDate != Start.AddDays(34)).ToList();
        var scorer = new ScriptedScorer(flagAt: [34]);

        AnomaliesOf(new MlSpikeDetector(_options, scorer).Detect(Context(sessions))).ShouldBeEmpty();
    }

    [Fact]
    public void Detect_InterpolatedDaysInHistory_AreCountedInTheEvidence()
    {
        var sessions = Days(40).Where(s => s.LocalDate != Start.AddDays(33)).ToList();
        var scorer = new ScriptedScorer(flagAt: [35]);

        var anomaly = AnomaliesOf(new MlSpikeDetector(_options, scorer).Detect(Context(sessions))).ShouldHaveSingleItem();

        anomaly.Evidence["interpolatedDaysInHistory"].ShouldBe(1m);
        anomaly.Evidence["interpolatedDaysInSegment"].ShouldBe(1m);
    }

    [Fact]
    public void Detect_ScorerReturningTheWrongNumberOfScores_Throws()
    {
        var scorer = new ScriptedScorer(flagAt: [], truncateBy: 1);

        Should.Throw<InvalidOperationException>(() => new MlSpikeDetector(_options, scorer).Detect(Context(Days(40))));
    }

    [Fact]
    public void Detect_SegmentsAreScoredIndependently_AndShortOnesAreSkipped()
    {
        // 35 measured days, a 6-day gap, then 10 more days: only the first segment is long enough to be scored.
        var sessions = MorningDays(35, i => 120);
        sessions.AddRange(Enumerable.Range(0, 10).Select(i => Session(Start.AddDays(41 + i), Slot.Morning, (200, 100))));
        var scorer = new ScriptedScorer(flagAt: Enumerable.Range(0, 100));

        var anomalies = AnomaliesOf(new MlSpikeDetector(_options, scorer).Detect(Context(sessions)));

        scorer.SeriesLengths.ShouldBe([35]);
        anomalies.Count.ShouldBe(5); // indices 30..34 of the one scored segment
        anomalies.Max(a => a.Window.From).ShouldBeLessThan(Start.AddDays(41));
    }

    [Fact]
    public void ChangePointDetector_UsesItsOwnSettingsAndAddsShiftEvidence()
    {
        var sessions = MorningDays(40, i => i < 35 ? 120 : 140);
        var scorer = new ScriptedScorer(flagAt: [35]);

        var anomaly = AnomaliesOf(new MlChangePointDetector(_options, scorer).Detect(Context(sessions))).ShouldHaveSingleItem();

        anomaly.DetectorId.Value.ShouldBe("mlnet-changepoint");
        anomaly.Type.ShouldBe(AnomalyType.ChangePoint);
        anomaly.Evidence["confidence"].ShouldBe(95m);
        anomaly.Evidence["historyLength"].ShouldBe(7m);
        anomaly.Evidence["previousMean"].ShouldBe(120m);
        anomaly.Evidence["shift"].ShouldBe(20m);
        scorer.ChangePointCalls.ShouldBe([(95.0, 7)]);
    }

    [Fact]
    public void SpikeDetector_PassesItsConfiguredConfidenceAndHistoryToTheScorer()
    {
        var scorer = new ScriptedScorer(flagAt: []);

        new MlSpikeDetector(_options, scorer).Detect(Context(Days(40)));

        scorer.SpikeCalls.ShouldBe([(99.9, 21)]);
    }

    private sealed class ScriptedScorer(IEnumerable<int> flagAt, double score = 1, double pValue = 0.5, int truncateBy = 0) : IStreamScorer
    {
        private readonly HashSet<int> _flags = [.. flagAt];

        public List<int> SeriesLengths { get; } = [];

        public List<(double Confidence, int History)> SpikeCalls { get; } = [];

        public List<(double Confidence, int History)> ChangePointCalls { get; } = [];

        public IReadOnlyList<StreamScore> DetectSpikes(IReadOnlyList<double> values, double confidence, int pValueHistoryLength)
        {
            SpikeCalls.Add((confidence, pValueHistoryLength));
            return Script(values);
        }

        public IReadOnlyList<StreamScore> DetectChangePoints(IReadOnlyList<double> values, double confidence, int changeHistoryLength)
        {
            ChangePointCalls.Add((confidence, changeHistoryLength));
            return Script(values);
        }

        private List<StreamScore> Script(IReadOnlyList<double> values)
        {
            SeriesLengths.Add(values.Count);
            return [.. Enumerable.Range(0, values.Count - truncateBy)
                .Select(i => new StreamScore(_flags.Contains(i), score, pValue))];
        }
    }
}
