namespace BpBastion.SeedGenerator;

/// <summary>The synthetic scenarios of SPEC section 6 (US-9).</summary>
public enum SeedScenario
{
    Stable = 1,
    RisingTrend = 2,
    SingleSpike = 3,
    LevelShift = 4,
    HighVariability = 5,
    MissingDays = 6,
    CriticalReading = 7,
}

public static class SeedScenarioNames
{
    private static readonly (SeedScenario Scenario, string Name)[] Map =
    [
        (SeedScenario.Stable, "stable"),
        (SeedScenario.RisingTrend, "rising-trend"),
        (SeedScenario.SingleSpike, "single-spike"),
        (SeedScenario.LevelShift, "level-shift"),
        (SeedScenario.HighVariability, "high-variability"),
        (SeedScenario.MissingDays, "missing-days"),
        (SeedScenario.CriticalReading, "critical-reading"),
    ];

    public static IReadOnlyList<string> All { get; } = [.. Map.Select(m => m.Name)];

    public static string Format(SeedScenario scenario) =>
        Array.Find(Map, m => m.Scenario == scenario).Name
        ?? throw new ArgumentOutOfRangeException(nameof(scenario), scenario, "Unknown scenario.");

    public static bool TryParse(string? name, out SeedScenario scenario)
    {
        foreach (var (candidate, candidateName) in Map)
        {
            if (string.Equals(candidateName, name, StringComparison.Ordinal))
            {
                scenario = candidate;
                return true;
            }
        }

        scenario = default;
        return false;
    }
}
