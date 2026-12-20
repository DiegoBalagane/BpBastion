using BpBastion.Domain.Analysis;
using BpBastion.Domain.Measurements;
using BpBastion.Domain.Settings;

namespace BpBastion.Domain.Tests.Analysis;

internal static class SessionBuilder
{
    public static readonly DateOnly Start = new(2026, 10, 1);

    public static SessionSnapshot Session(DateOnly date, Slot slot, params (int Systolic, int Diastolic)[] readings)
    {
        var hour = slot == Slot.Morning ? 7 : 20;
        return new SessionSnapshot(
            date,
            slot,
            [.. readings.Select(r => TestData.Bp(r.Systolic, r.Diastolic))],
            new DateTimeOffset(date.Year, date.Month, date.Day, hour, 10, 0, TimeSpan.Zero));
    }

    /// <summary>One morning session per day starting at <see cref="Start"/>; each entry is that session's single reading.</summary>
    public static List<SessionSnapshot> MorningDays(params int[] systolic) =>
        [.. systolic.Select((s, i) => Session(Start.AddDays(i), Slot.Morning, (s, 80)))];

    public static List<SessionSnapshot> MorningDays(int days, Func<int, int> systolicOf, int diastolic = 80) =>
        [.. Enumerable.Range(0, days).Select(i => Session(Start.AddDays(i), Slot.Morning, (systolicOf(i), diastolic)))];

    public static DetectionContext Context(
        IReadOnlyList<SessionSnapshot> sessions,
        ThresholdProfile? thresholds = null,
        bool truncated = false) =>
        new(TestData.User, sessions, thresholds ?? ThresholdProfile.Default, new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero), truncated);

    public static IReadOnlyList<Anomaly> AnomaliesOf(DetectionOutcome outcome) =>
        outcome.ShouldBeOfType<DetectionOutcome.Completed>().Anomalies;
}
