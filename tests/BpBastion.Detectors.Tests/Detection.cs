using BpBastion.Domain.Analysis;
using BpBastion.Domain.Common;
using BpBastion.Domain.Settings;
using BpBastion.Infrastructure.Analysis;
using BpBastion.SeedGenerator;
using BpBastion.TestSupport;

namespace BpBastion.Detectors.Tests;

/// <summary>Seeds used by every scenario test. The generator is deterministic, so a seed is a fixed, reviewable fixture.</summary>
internal static class Seeds
{
    public static readonly int[] Several = [ScenarioGenerator.DefaultSeed, 1, 2, 3, 4, 5];

    public static readonly int[] WithoutDefault = [1, 2, 3, 4, 5];

    public static TheoryData<int> Data(params int[] seeds)
    {
        var data = new TheoryData<int>();
        foreach (var seed in seeds)
        {
            data.Add(seed);
        }

        return data;
    }
}

internal static class Detection
{
    public static readonly MlDetectionOptions MlOptions = new();

    public static readonly IStreamScorer Scorer = new MlNetStreamScorer();

    public static CriticalThresholdDetector Critical() => new();

    public static ElevatedStreakDetector Streak() => new(new ElevatedStreakOptions());

    public static JumpVsBaselineDetector Jump() => new(new JumpVsBaselineOptions());

    public static MlSpikeDetector Spike() => new(MlOptions, Scorer);

    public static MlChangePointDetector ChangePoint() => new(MlOptions, Scorer);

    /// <summary>Day indexes (0 = first seeded day) of the anomalies, by the last day of their window.</summary>
    public static List<int> DayIndexes(IAnomalyDetector detector, IReadOnlyList<SessionSnapshot> sessions) =>
        [.. Anomalies(detector, sessions).Select(a => a.Window.To.DayNumber - SeedSeries.FirstDay.DayNumber)];

    public static IReadOnlyList<Anomaly> Anomalies(IAnomalyDetector detector, IReadOnlyList<SessionSnapshot> sessions) =>
        detector.Detect(SeedSeries.Context(sessions)).ShouldBeOfType<DetectionOutcome.Completed>().Anomalies;

    /// <summary>History port over an in-memory series: returns the sessions inside the requested range.</summary>
    public sealed class SeriesHistory(IReadOnlyList<SessionSnapshot> all) : IMeasurementHistory
    {
        public Task<HistoryWindow> LoadAsync(UserId userId, DateOnly rangeStart, DateOnly rangeEnd, CancellationToken cancellationToken)
        {
            var inRange = all.Where(s => s.LocalDate >= rangeStart && s.LocalDate <= rangeEnd).ToList();
            return Task.FromResult(new HistoryWindow(inRange, ThresholdProfile.Default, all.Any(s => s.LocalDate < rangeStart)));
        }
    }

    public static AnalysisService RuleService(IReadOnlyList<SessionSnapshot> series) =>
        new(new SeriesHistory(series), [Critical(), Streak(), Jump()], new AnalysisOptions(), Clock());

    public static AnalysisService MlService(IReadOnlyList<SessionSnapshot> series) =>
        new(new SeriesHistory(series), [Spike(), ChangePoint()], MlOptions.ContextDays, Clock());

    private static FakeClock Clock() => new(new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero));
}
