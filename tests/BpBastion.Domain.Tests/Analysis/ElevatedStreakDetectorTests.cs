using BpBastion.Domain.Analysis;
using BpBastion.Domain.Measurements;
using static BpBastion.Domain.Tests.Analysis.SessionBuilder;

namespace BpBastion.Domain.Tests.Analysis;

public class ElevatedStreakDetectorTests
{
    private const int High = 140; // average >= 135: Elevated
    private const int Mid = 132; // Borderline
    private const int Low = 120; // Normal

    private readonly ElevatedStreakDetector _detector = new(new ElevatedStreakOptions { Length = 3 });

    [Fact]
    public void Detect_FewerSessionsThanLength_ReportsInsufficientData_BR9()
    {
        var outcome = _detector.Detect(Context(MorningDays(High, High)));

        var insufficient = outcome.ShouldBeOfType<DetectionOutcome.InsufficientData>();
        insufficient.Required.ShouldBe(new MinimumData(3, DataUnit.Sessions));
        insufficient.Available.ShouldBe(2);
    }

    [Fact]
    public void Detect_ExactlyLengthElevatedSessions_RaisesOneWarningWithTheRunWindow()
    {
        var sessions = MorningDays(High, High, High);

        var anomaly = AnomaliesOf(_detector.Detect(Context(sessions))).ShouldHaveSingleItem();

        anomaly.Type.ShouldBe(AnomalyType.ElevatedStreak);
        anomaly.Severity.ShouldBe(AnomalySeverity.Warning);
        anomaly.Window.ShouldBe(new DataWindow(Start, Start.AddDays(2)));
        anomaly.OccurredAtUtc.ShouldBe(sessions[2].LastMeasuredAtUtc);
        anomaly.Evidence["sessions"].ShouldBe(3m);
        anomaly.Evidence["meanSystolic"].ShouldBe(140m);
    }

    [Fact]
    public void Detect_OneBorderlineSessionInTheMiddle_BreaksTheRun()
    {
        AnomaliesOf(_detector.Detect(Context(MorningDays(High, High, Mid, High, High)))).ShouldBeEmpty();
    }

    [Fact]
    public void Detect_LongerRun_IsReportedOnceFromItsStart()
    {
        var anomalies = AnomaliesOf(_detector.Detect(Context(MorningDays(Low, High, High, High, High, High, Low))));

        anomalies.ShouldHaveSingleItem().Window.ShouldBe(new DataWindow(Start.AddDays(1), Start.AddDays(3)));
    }

    [Fact]
    public void Detect_TwoSeparateRuns_AreTwoAnomalies()
    {
        var anomalies = AnomaliesOf(_detector.Detect(Context(MorningDays(High, High, High, Low, High, High, High))));

        anomalies.Select(a => a.Window.From).ShouldBe([Start, Start.AddDays(4)]);
    }

    [Fact]
    public void Detect_RunStartingAtTheFirstLoadedSession_IsSkippedWhenHistoryWasTruncated()
    {
        // The run may have started before the loaded window, so alerting on its "start" would be misleading.
        var sessions = MorningDays(High, High, High, Low);

        AnomaliesOf(_detector.Detect(Context(sessions, truncated: true))).ShouldBeEmpty();
        AnomaliesOf(_detector.Detect(Context(sessions, truncated: false))).ShouldHaveSingleItem();
    }

    [Fact]
    public void Detect_ElevatedIsJudgedOnTheSessionMean_NotOnASingleReading()
    {
        // One 150/95 reading but a session mean of 125/80 is not elevated.
        var mixed = Session(Start, Slot.Morning, (150, 95), (100, 65));
        var sessions = new List<SessionSnapshot>
        {
            mixed,
            Session(Start.AddDays(1), Slot.Morning, (150, 95), (100, 65)),
            Session(Start.AddDays(2), Slot.Morning, (150, 95), (100, 65)),
        };

        AnomaliesOf(_detector.Detect(Context(sessions))).ShouldBeEmpty();
    }

    [Fact]
    public void Detect_ElevatedByDiastolicAlone_Counts()
    {
        var sessions = Enumerable.Range(0, 3)
            .Select(i => Session(Start.AddDays(i), Slot.Morning, (120, 86)))
            .ToList();

        AnomaliesOf(_detector.Detect(Context(sessions))).ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData(2, 2, 1)]
    [InlineData(4, 3, 0)]
    public void Detect_HonoursTheConfiguredLength(int length, int elevatedRun, int expected)
    {
        var detector = new ElevatedStreakDetector(new ElevatedStreakOptions { Length = length });
        var values = Enumerable.Repeat(High, elevatedRun).Concat([Low, Low]).ToArray();

        AnomaliesOf(detector.Detect(Context(MorningDays(values)))).Count.ShouldBe(expected);
    }

    [Theory]
    [InlineData(2, "sesje", "miały")]
    [InlineData(4, "sesje", "miały")]
    [InlineData(5, "sesji", "miało")]
    [InlineData(12, "sesji", "miało")]
    [InlineData(22, "sesje", "miały")]
    public void Detect_PolishPluralFormFollowsTheStreakLength(int length, string noun, string verb)
    {
        var detector = new ElevatedStreakDetector(new ElevatedStreakOptions { Length = length });

        var anomaly = AnomaliesOf(detector.Detect(Context(MorningDays(length, _ => High)))).ShouldHaveSingleItem();

        anomaly.Explanation.ShouldContain($"{length} {noun} pomiarowe z rzędu");
        anomaly.Explanation.ShouldContain(verb);
    }
}
