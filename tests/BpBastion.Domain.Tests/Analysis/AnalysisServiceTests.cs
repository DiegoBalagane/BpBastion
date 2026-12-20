using BpBastion.Domain.Analysis;
using BpBastion.Domain.Common;
using BpBastion.Domain.Settings;
using BpBastion.TestSupport;
using static BpBastion.Domain.Tests.Analysis.SessionBuilder;

namespace BpBastion.Domain.Tests.Analysis;

public class AnalysisServiceTests
{
    private static readonly DateOnly From = new(2026, 10, 10);
    private static readonly DateOnly To = new(2026, 10, 20);

    private readonly FakeClock _clock = new(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));

    private AnalysisService Service(FakeHistory history, params IAnomalyDetector[] detectors) =>
        new(history, detectors, contextDays: 14, _clock);

    [Fact]
    public async Task AnalyzeAsync_LoadsTheRangeExtendedBackwardsByTheContextDays()
    {
        var history = new FakeHistory([]);

        await Service(history).AnalyzeAsync(TestData.User, From, To, CancellationToken.None);

        history.Calls.ShouldHaveSingleItem().ShouldBe((TestData.User, From.AddDays(-14), To));
    }

    [Fact]
    public async Task AnalyzeAsync_PassesSessionsThresholdsAndTruncationFlagToTheDetectors()
    {
        var sessions = MorningDays(120);
        var custom = ThresholdProfile.Create(120, 75, 125, 80, 170, 105).Value;
        var detector = new RecordingDetector(new MinimumData(1, DataUnit.Sessions), []);

        await Service(new FakeHistory(sessions, custom, hasEarlierData: true), detector)
            .AnalyzeAsync(TestData.User, From, To, CancellationToken.None);

        var seen = detector.Contexts.ShouldHaveSingleItem();
        seen.Sessions.ShouldBe(sessions);
        seen.Thresholds.ShouldBe(custom);
        seen.HistoryTruncated.ShouldBeTrue();
        seen.UserId.ShouldBe(TestData.User);
        seen.EvaluatedAtUtc.ShouldBe(_clock.GetUtcNow());
    }

    [Fact]
    public async Task AnalyzeAsync_DetectorBelowItsMinimum_IsSkippedWithoutBeingCalled_BR9()
    {
        var detector = new RecordingDetector(new MinimumData(5, DataUnit.Sessions), [AnomalyOn(From)]);

        var result = await Service(new FakeHistory(MorningDays(120, 121, 122)), detector)
            .AnalyzeAsync(TestData.User, From, To, CancellationToken.None);

        detector.Contexts.ShouldBeEmpty();
        result.Anomalies.ShouldBeEmpty();
        result.Evaluated.ShouldBeEmpty();
        var skip = result.Skipped.ShouldHaveSingleItem();
        skip.DetectorId.ShouldBe(detector.Id);
        skip.Available.ShouldBe(3);
        skip.Required.Count.ShouldBe(5);
    }

    [Fact]
    public async Task AnalyzeAsync_DetectorThatReportsInsufficientDataItself_IsSkipped()
    {
        var detector = new InsufficientDetector();

        var result = await Service(new FakeHistory(MorningDays(120)), detector)
            .AnalyzeAsync(TestData.User, From, To, CancellationToken.None);

        result.Skipped.ShouldHaveSingleItem().Available.ShouldBe(0);
        result.Evaluated.ShouldBeEmpty();
    }

    [Fact]
    public async Task AnalyzeAsync_OnlyAnomaliesEndingInsideTheRangeAreReturned()
    {
        var inside = AnomalyOn(From);
        var onLastDay = AnomalyOn(To);
        var contextOnly = AnomalyOn(From.AddDays(-1)); // belongs to the look-back, already reported earlier
        var afterRange = AnomalyOn(To.AddDays(1));
        var detector = new RecordingDetector(new MinimumData(0, DataUnit.Sessions), [inside, onLastDay, contextOnly, afterRange]);

        var result = await Service(new FakeHistory([]), detector).AnalyzeAsync(TestData.User, From, To, CancellationToken.None);

        result.Anomalies.ShouldBe([inside, onLastDay]);
        result.Evaluated.ShouldBe([detector.Id]);
    }

    [Fact]
    public async Task AnalyzeAsync_CombinesResultsOfSeveralDetectors()
    {
        var a = new RecordingDetector(new MinimumData(0, DataUnit.Sessions), [AnomalyOn(From)], "detector-a");
        var b = new RecordingDetector(new MinimumData(0, DataUnit.Sessions), [AnomalyOn(To)], "detector-b");

        var result = await Service(new FakeHistory([]), a, b).AnalyzeAsync(TestData.User, From, To, CancellationToken.None);

        result.Anomalies.Count.ShouldBe(2);
        result.Evaluated.Select(d => d.Value).ShouldBe(["detector-a", "detector-b"]);
    }

    [Theory]
    [InlineData(-1)] // To before From
    [InlineData(400)] // 401 days inclusive
    public async Task AnalyzeAsync_InvalidRange_Throws(int extraDays)
    {
        var service = Service(new FakeHistory([]));

        await Should.ThrowAsync<ArgumentOutOfRangeException>(
            () => service.AnalyzeAsync(TestData.User, From, From.AddDays(extraDays), CancellationToken.None));
    }

    [Fact]
    public async Task AnalyzeAsync_RangeOfExactlyMaxDays_IsAccepted()
    {
        var service = Service(new FakeHistory([]));

        await Should.NotThrowAsync(
            () => service.AnalyzeAsync(TestData.User, From, From.AddDays(AnalysisService.MaxRangeDays - 1), CancellationToken.None));
    }

    [Fact]
    public async Task AnalyzeAsync_EmptyUser_Throws()
    {
        var service = Service(new FakeHistory([]));

        await Should.ThrowAsync<ArgumentException>(
            () => service.AnalyzeAsync(new UserId(Guid.Empty), From, To, CancellationToken.None));
    }

    [Fact]
    public async Task AnalyzeAsync_ContextDaysCanComeFromOptions()
    {
        var history = new FakeHistory([]);
        var service = new AnalysisService(history, [], new AnalysisOptions(), _clock);

        await service.AnalyzeAsync(TestData.User, From, To, CancellationToken.None);

        history.Calls.Single().RangeStart.ShouldBe(From.AddDays(-new AnalysisOptions().ContextDays));
    }

    private static Anomaly AnomalyOn(DateOnly day) => new(
        new DetectorId("fake-detector"),
        AnomalyType.Spike,
        AnomalySeverity.Info,
        new DateTimeOffset(day.Year, day.Month, day.Day, 7, 0, 0, TimeSpan.Zero),
        new DataWindow(day, day),
        "x",
        new Dictionary<string, decimal>());

    private sealed class FakeHistory(
        IReadOnlyList<SessionSnapshot> sessions,
        ThresholdProfile? thresholds = null,
        bool hasEarlierData = false) : IMeasurementHistory
    {
        public List<(UserId User, DateOnly RangeStart, DateOnly RangeEnd)> Calls { get; } = [];

        public Task<HistoryWindow> LoadAsync(UserId userId, DateOnly rangeStart, DateOnly rangeEnd, CancellationToken cancellationToken)
        {
            Calls.Add((userId, rangeStart, rangeEnd));
            return Task.FromResult(new HistoryWindow(sessions, thresholds ?? ThresholdProfile.Default, hasEarlierData));
        }
    }

    private sealed class RecordingDetector(MinimumData minimum, IReadOnlyList<Anomaly> anomalies, string id = "recording-detector")
        : IAnomalyDetector
    {
        public DetectorId Id { get; } = new(id);

        public MinimumData MinimumData { get; } = minimum;

        public List<DetectionContext> Contexts { get; } = [];

        public DetectionOutcome Detect(DetectionContext context)
        {
            Contexts.Add(context);
            return new DetectionOutcome.Completed(anomalies);
        }
    }

    private sealed class InsufficientDetector : IAnomalyDetector
    {
        public DetectorId Id { get; } = new("insufficient-detector");

        public MinimumData MinimumData { get; } = MinimumData.None;

        public DetectionOutcome Detect(DetectionContext context) =>
            new DetectionOutcome.InsufficientData(MinimumData.None, 0);
    }
}
