using BpBastion.Domain.Analysis;
using BpBastion.Domain.Measurements;
using BpBastion.Domain.Settings;
using static BpBastion.Domain.Tests.Analysis.SessionBuilder;

namespace BpBastion.Domain.Tests.Analysis;

public class CriticalThresholdDetectorTests
{
    private readonly CriticalThresholdDetector _detector = new();

    [Fact]
    public void Detect_NoReadings_ReportsInsufficientData_BR9()
    {
        var outcome = _detector.Detect(Context([]));

        var insufficient = outcome.ShouldBeOfType<DetectionOutcome.InsufficientData>();
        insufficient.Required.ShouldBe(new MinimumData(1, DataUnit.Readings));
        insufficient.Available.ShouldBe(0);
    }

    [Theory]
    [InlineData(179, 109, 0)]
    [InlineData(180, 109, 1)] // BR-7: >= on systolic
    [InlineData(179, 110, 1)] // BR-7: >= on diastolic
    [InlineData(180, 110, 1)]
    public void Detect_BoundaryValues(int systolic, int diastolic, int expectedAnomalies)
    {
        var outcome = _detector.Detect(Context([Session(Start, Slot.Morning, (systolic, diastolic))]));

        AnomaliesOf(outcome).Count.ShouldBe(expectedAnomalies);
    }

    [Fact]
    public void Detect_CriticalReading_BuildsASessionScopedCriticalAnomaly()
    {
        var session = Session(Start, Slot.Evening, (120, 80), (185, 95), (190, 100));

        var anomaly = AnomaliesOf(_detector.Detect(Context([session]))).ShouldHaveSingleItem();

        anomaly.DetectorId.ShouldBe(CriticalThresholdDetector.DetectorIdValue);
        anomaly.Type.ShouldBe(AnomalyType.CriticalReading);
        anomaly.Severity.ShouldBe(AnomalySeverity.Critical);
        anomaly.Window.ShouldBe(new DataWindow(Start, Start));
        anomaly.OccurredAtUtc.ShouldBe(session.LastMeasuredAtUtc);
        anomaly.SubjectKey.ShouldBe("evening");
        anomaly.Evidence["criticalReadings"].ShouldBe(2m);
        anomaly.Evidence["sessionReadings"].ShouldBe(3m);
        anomaly.Evidence["maxSystolic"].ShouldBe(190m);
        anomaly.Evidence["maxDiastolic"].ShouldBe(100m);
        anomaly.Explanation.ShouldContain("112"); // BR-7 wording
        anomaly.Explanation.ShouldContain("SBP ≥ 180");
    }

    [Fact]
    public void Detect_TwoCriticalSessionsOnTheSameDay_AreTwoAnomaliesWithDistinctSubjectKeys()
    {
        var sessions = new List<SessionSnapshot>
        {
            Session(Start, Slot.Morning, (185, 100)),
            Session(Start, Slot.Evening, (186, 100)),
        };

        var anomalies = AnomaliesOf(_detector.Detect(Context(sessions)));

        anomalies.Select(a => a.SubjectKey).ShouldBe(["morning", "evening"]);
        anomalies.Select(a => Alert.BuildDedupKey(TestData.User, a)).Distinct().Count().ShouldBe(2);
    }

    [Fact]
    public void Detect_UsesThePerUserCriticalThreshold()
    {
        var custom = ThresholdProfile.Create(130, 80, 135, 85, 160, 100).Value;
        var context = Context([Session(Start, Slot.Morning, (165, 90))], custom);

        AnomaliesOf(_detector.Detect(context)).ShouldHaveSingleItem().Explanation.ShouldContain("SBP ≥ 160");
        AnomaliesOf(_detector.Detect(Context([Session(Start, Slot.Morning, (165, 90))]))).ShouldBeEmpty();
    }

    [Fact]
    public void Detect_NonCriticalSessionsAmongCriticalOnes_AreSkipped()
    {
        var sessions = new List<SessionSnapshot>
        {
            Session(Start, Slot.Morning, (120, 80)),
            Session(Start.AddDays(1), Slot.Morning, (181, 90)),
        };

        AnomaliesOf(_detector.Detect(Context(sessions))).ShouldHaveSingleItem().Window.From.ShouldBe(Start.AddDays(1));
    }
}
