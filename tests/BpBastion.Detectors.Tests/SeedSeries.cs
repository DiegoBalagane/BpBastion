using BpBastion.Domain.Analysis;
using BpBastion.Domain.Common;
using BpBastion.Domain.Measurements;
using BpBastion.Domain.Settings;
using BpBastion.SeedGenerator;

namespace BpBastion.Detectors.Tests;

/// <summary>Turns SeedGenerator output into the sessions the detectors consume.</summary>
internal static class SeedSeries
{
    public static readonly UserId User = new(Guid.Parse("11111111-1111-1111-1111-111111111111"));

    public static readonly DateOnly LastDay = new(2026, 12, 19);

    public static readonly DateOnly FirstDay = LastDay.AddDays(-(ScenarioGenerator.Days - 1));

    public static DateOnly DayOf(int index) => FirstDay.AddDays(index);

    public static List<SessionSnapshot> Sessions(SeedScenario scenario, int seed = ScenarioGenerator.DefaultSeed) =>
        ToSessions(ScenarioGenerator.Generate(scenario, LastDay, seed));

    public static List<SessionSnapshot> ToSessions(IEnumerable<SeedReading> readings) =>
        [.. readings
            .GroupBy(r => (r.Date, r.Slot))
            .OrderBy(g => g.Key.Date)
            .ThenBy(g => g.Key.Slot)
            .Select(g => new SessionSnapshot(
                g.Key.Date,
                g.Key.Slot,
                [.. g.Select(r => BloodPressure.Create(r.Systolic, r.Diastolic).Value)],
                new DateTimeOffset(g.Key.Date.ToDateTime(g.Max(r => r.LocalTime), DateTimeKind.Utc))))];

    public static DetectionContext Context(IReadOnlyList<SessionSnapshot> sessions) =>
        new(User, sessions, ThresholdProfile.Default, new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero));
}
