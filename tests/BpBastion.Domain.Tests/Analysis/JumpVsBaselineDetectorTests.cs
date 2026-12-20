using BpBastion.Domain.Analysis;
using static BpBastion.Domain.Tests.Analysis.SessionBuilder;

namespace BpBastion.Domain.Tests.Analysis;

public class JumpVsBaselineDetectorTests
{
    // Eight calm days: mean 120, sample SD ~1.4, below the 2 mmHg floor, so the floor (2) is the effective SD.
    private static readonly int[] Baseline = [120, 122, 118, 121, 119, 120, 122, 118];

    private readonly JumpVsBaselineDetector _detector = new(new JumpVsBaselineOptions());

    private static List<SessionSnapshot> BaselinePlus(int next) => MorningDays([.. Baseline, next]);

    [Fact]
    public void Detect_FewerSessionsThanMinimum_ReportsInsufficientData_BR9()
    {
        var outcome = _detector.Detect(Context(MorningDays(120, 120, 120, 120, 120, 120)));

        var insufficient = outcome.ShouldBeOfType<DetectionOutcome.InsufficientData>();
        insufficient.Required.Count.ShouldBe(7);
        insufficient.Available.ShouldBe(6);
    }

    [Fact]
    public void Detect_FirstSessionsWithoutEnoughBaseline_AreNeverFlagged()
    {
        // 7 sessions in total satisfy BR-9, but the 7th has only 6 earlier sessions to compare with.
        AnomaliesOf(_detector.Detect(Context(MorningDays(120, 120, 120, 120, 120, 120, 200)))).ShouldBeEmpty();
    }

    [Fact]
    public void Detect_LargeUpwardJump_RaisesAWarningWithEvidence()
    {
        var anomaly = AnomaliesOf(_detector.Detect(Context(BaselinePlus(150)))).ShouldHaveSingleItem();

        anomaly.Type.ShouldBe(AnomalyType.JumpVsBaseline);
        anomaly.Severity.ShouldBe(AnomalySeverity.Warning);
        anomaly.Window.ShouldBe(new DataWindow(Start.AddDays(8), Start.AddDays(8)));
        anomaly.Evidence["systolic"].ShouldBe(150m);
        anomaly.Evidence["baselineMean"].ShouldBe(120m);
        anomaly.Evidence["baselineSessions"].ShouldBe(8m);
        anomaly.Evidence["zScore"].ShouldBe(15m); // (150 - 120) / the 2 mmHg SD floor
        anomaly.Evidence["zThreshold"].ShouldBe(2.5m);
    }

    [Fact]
    public void Detect_LargeDownwardJump_IsInfoSeverity()
    {
        var anomaly = AnomaliesOf(_detector.Detect(Context(BaselinePlus(95)))).ShouldHaveSingleItem();

        anomaly.Severity.ShouldBe(AnomalySeverity.Info);
        anomaly.Evidence["zScore"].ShouldBe(-12.5m);
        anomaly.Explanation.ShouldContain("niższe");
    }

    [Theory]
    [InlineData(134, 0)] // 14 mmHg above the mean: z = 7 but below MinimumAbsoluteDeviation (15)
    [InlineData(135, 1)] // exactly 15 above: flagged
    public void Detect_AbsoluteDeviationFloor_BoundaryIsInclusive(int next, int expected)
    {
        AnomaliesOf(_detector.Detect(Context(BaselinePlus(next)))).Count.ShouldBe(expected);
    }

    [Fact]
    public void Detect_ZScoreBelowThreshold_IsNotFlagged_EvenWithLargeAbsoluteDeviation()
    {
        // Noisy baseline (SD ~15): +16 is above the absolute floor but only ~1 SD.
        var noisy = MorningDays(100, 130, 105, 125, 110, 135, 115, 128, 145);

        AnomaliesOf(_detector.Detect(Context(noisy))).ShouldBeEmpty();
    }

    [Fact]
    public void Detect_BaselineLooksBackOnlyBaselineDays()
    {
        // Eight old calm sessions, then a 30-day silence, then a high session: the old ones are outside 14 days,
        // so there is no baseline and nothing may be flagged.
        var old = MorningDays([.. Baseline]);
        var late = Session(Start.AddDays(40), Domain.Measurements.Slot.Morning, (200, 100));
        List<SessionSnapshot> sessions = [.. old, late];

        AnomaliesOf(_detector.Detect(Context(sessions))).ShouldBeEmpty();
    }

    [Fact]
    public void Detect_RespectsConfiguredThresholds()
    {
        var strict = new JumpVsBaselineDetector(new JumpVsBaselineOptions { MinimumAbsoluteDeviation = 5, ZScoreThreshold = 2m });

        AnomaliesOf(strict.Detect(Context(BaselinePlus(127)))).ShouldHaveSingleItem();
        AnomaliesOf(_detector.Detect(Context(BaselinePlus(127)))).ShouldBeEmpty();
    }
}
