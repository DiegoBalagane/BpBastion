using BpBastion.Domain.Analysis;
using BpBastion.Domain.Common;
using BpBastion.TestSupport;

namespace BpBastion.Domain.Tests.Analysis;

public class AlertTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Day = new(2026, 12, 19);

    private readonly FakeClock _clock = new(Now);

    private static Anomaly AnomalyOf(
        string detector = "critical-threshold",
        DateOnly? from = null,
        DateOnly? to = null,
        string subject = "morning") => new(
            new DetectorId(detector),
            AnomalyType.CriticalReading,
            AnomalySeverity.Critical,
            Now.AddHours(-2),
            new DataWindow(from ?? Day, to ?? Day),
            "explanation",
            new Dictionary<string, decimal> { ["maxSystolic"] = 190m },
            subject);

    [Fact]
    public void Raise_CopiesTheAnomalyAndStartsOpen()
    {
        var anomaly = AnomalyOf();

        var alert = Alert.Raise(TestData.User, anomaly, _clock);

        alert.UserId.ShouldBe(TestData.User);
        alert.DetectorId.Value.ShouldBe("critical-threshold");
        alert.Type.ShouldBe(AnomalyType.CriticalReading);
        alert.Severity.ShouldBe(AnomalySeverity.Critical);
        alert.Window.ShouldBe(anomaly.Window);
        alert.OccurredAtUtc.ShouldBe(anomaly.OccurredAtUtc);
        alert.Explanation.ShouldBe("explanation");
        alert.Evidence["maxSystolic"].ShouldBe(190m);
        alert.Status.ShouldBe(AlertStatus.Open);
        alert.CreatedAtUtc.ShouldBe(Now);
        alert.AcknowledgedAtUtc.ShouldBeNull();
    }

    [Fact]
    public void Raise_CopiesEvidence_SoLaterChangesToTheSourceDoNotLeakIn()
    {
        var evidence = new Dictionary<string, decimal> { ["a"] = 1m };
        var anomaly = AnomalyOf() with { Evidence = evidence };

        var alert = Alert.Raise(TestData.User, anomaly, _clock);
        evidence["a"] = 99m;

        alert.Evidence["a"].ShouldBe(1m);
    }

    [Fact]
    public void Raise_RaisesAlertRaisedEventWithTheIdentifyingFieldsOnly()
    {
        var alert = Alert.Raise(TestData.User, AnomalyOf(), _clock);

        var evt = alert.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<AlertRaised>();
        evt.AlertId.ShouldBe(alert.Id);
        evt.UserId.ShouldBe(TestData.User);
        evt.DetectorId.Value.ShouldBe("critical-threshold");
        evt.Severity.ShouldBe(AnomalySeverity.Critical);
        evt.WindowFrom.ShouldBe(Day);
        evt.WindowTo.ShouldBe(Day);
    }

    [Fact]
    public void Raise_EmptyUser_Throws()
    {
        Should.Throw<ArgumentException>(() => Alert.Raise(new UserId(Guid.Empty), AnomalyOf(), _clock));
    }

    // ---- BR-13: dedup key ----

    [Fact]
    public void DedupKey_SameUserDetectorWindowAndSubject_IsIdenticalAcrossRuns()
    {
        var first = Alert.Raise(TestData.User, AnomalyOf(), _clock);
        _clock.Advance(TimeSpan.FromHours(5));
        var second = Alert.Raise(TestData.User, AnomalyOf(), _clock);

        second.DedupKey.ShouldBe(first.DedupKey);
        second.Id.ShouldNotBe(first.Id);
    }

    [Fact]
    public void DedupKey_HasAStableDocumentedFormat()
    {
        // Persisted keys must not change shape between releases, or old alerts would be duplicated.
        Alert.BuildDedupKey(TestData.User, AnomalyOf(from: new DateOnly(2026, 12, 17), to: Day))
            .ShouldBe("11111111111111111111111111111111:critical-threshold:20261217:20261219:morning");
    }

    [Theory]
    [InlineData("other-detector", "2026-12-19", "2026-12-19", "morning")]
    [InlineData("critical-threshold", "2026-12-18", "2026-12-19", "morning")]
    [InlineData("critical-threshold", "2026-12-19", "2026-12-20", "morning")]
    [InlineData("critical-threshold", "2026-12-19", "2026-12-19", "evening")]
    public void DedupKey_AnyDifferingPart_ProducesADifferentKey(string detector, string from, string to, string subject)
    {
        var baseline = Alert.BuildDedupKey(TestData.User, AnomalyOf());

        var other = AnomalyOf(detector, DateOnly.Parse(from, System.Globalization.CultureInfo.InvariantCulture), DateOnly.Parse(to, System.Globalization.CultureInfo.InvariantCulture), subject);

        Alert.BuildDedupKey(TestData.User, other).ShouldNotBe(baseline);
    }

    [Fact]
    public void DedupKey_DifferentUser_ProducesADifferentKey()
    {
        Alert.BuildDedupKey(TestData.OtherUser, AnomalyOf()).ShouldNotBe(Alert.BuildDedupKey(TestData.User, AnomalyOf()));
    }

    [Fact]
    public void DedupKey_ExceedingTheColumnLength_Throws()
    {
        var anomaly = AnomalyOf(subject: new string('x', Alert.DedupKeyMaxLength));

        Should.Throw<InvalidOperationException>(() => Alert.BuildDedupKey(TestData.User, anomaly));
    }

    // ---- Acknowledge ----

    [Fact]
    public void Acknowledge_SetsStatusAndTimestamp()
    {
        var alert = Alert.Raise(TestData.User, AnomalyOf(), _clock);
        _clock.Advance(TimeSpan.FromMinutes(30));

        alert.Acknowledge(_clock);

        alert.Status.ShouldBe(AlertStatus.Acknowledged);
        alert.AcknowledgedAtUtc.ShouldBe(Now.AddMinutes(30));
    }

    [Fact]
    public void Acknowledge_Twice_KeepsTheFirstTimestamp()
    {
        var alert = Alert.Raise(TestData.User, AnomalyOf(), _clock);
        alert.Acknowledge(_clock);
        _clock.Advance(TimeSpan.FromHours(1));

        alert.Acknowledge(_clock);

        alert.AcknowledgedAtUtc.ShouldBe(Now);
    }
}
