using BpBastion.Domain.Analysis;
using BpBastion.SeedGenerator;
using static BpBastion.Detectors.Tests.Detection;

namespace BpBastion.Detectors.Tests;

/// <summary>Rule detectors against the synthetic scenarios of SPEC section 6 (deterministic seeds).</summary>
public class RuleDetectorScenarioTests
{
    public static TheoryData<int> AllSeeds => Seeds.Data(Seeds.Several);

    [Theory]
    [MemberData(nameof(AllSeeds))]
    public void CriticalReading_IsFoundExactlyOnTheCriticalDay_AsCritical(int seed)
    {
        var sessions = SeedSeries.Sessions(SeedScenario.CriticalReading, seed);

        var anomaly = Anomalies(Critical(), sessions).ShouldHaveSingleItem();

        anomaly.Severity.ShouldBe(AnomalySeverity.Critical);
        anomaly.Window.From.ShouldBe(SeedSeries.DayOf(ScenarioGenerator.CriticalDay));
        anomaly.SubjectKey.ShouldBe("evening");
    }

    [Theory]
    [InlineData(SeedScenario.Stable)]
    [InlineData(SeedScenario.RisingTrend)]
    [InlineData(SeedScenario.SingleSpike)]
    [InlineData(SeedScenario.LevelShift)]
    [InlineData(SeedScenario.HighVariability)]
    [InlineData(SeedScenario.MissingDays)]
    public void CriticalThreshold_NeverFiresOnScenariosWithoutACriticalReading(SeedScenario scenario)
    {
        foreach (var seed in Seeds.Several)
        {
            DayIndexes(Critical(), SeedSeries.Sessions(scenario, seed)).ShouldBeEmpty();
        }
    }

    [Theory]
    [MemberData(nameof(AllSeeds))]
    public void SingleSpike_IsFoundByTheJumpDetectorOnTheSpikeDay_AndNotByTheStreakDetector(int seed)
    {
        var sessions = SeedSeries.Sessions(SeedScenario.SingleSpike, seed);

        DayIndexes(Jump(), sessions).ShouldContain(ScenarioGenerator.SpikeDay);
        DayIndexes(Streak(), sessions).ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(AllSeeds))]
    public void LevelShift_StartsAStreakAndTriggersJumpsRightAfterTheStep(int seed)
    {
        var sessions = SeedSeries.Sessions(SeedScenario.LevelShift, seed);
        var step = ScenarioGenerator.LevelShiftDay;

        // The streak needs 3 sessions, so it is reported on the 2nd day after the step (morning + evening of day 45, 46).
        DayIndexes(Streak(), sessions).ShouldContain(d => d >= step && d <= step + 3);
        DayIndexes(Jump(), sessions).ShouldContain(d => d >= step && d <= step + 4);
    }

    [Theory]
    [MemberData(nameof(AllSeeds))]
    public void RisingTrend_ProducesRepeatedStreakAlertsThatReachTheElevatedLevel(int seed)
    {
        var days = DayIndexes(Streak(), SeedSeries.Sessions(SeedScenario.RisingTrend, seed));

        days.Count.ShouldBeGreaterThanOrEqualTo(3);
        days.Max().ShouldBeGreaterThanOrEqualTo(45); // the ramp crosses 135 mmHg in its second half
    }

    [Theory]
    [MemberData(nameof(AllSeeds))]
    public void HighVariability_ProducesManyStreakAlerts(int seed)
    {
        DayIndexes(Streak(), SeedSeries.Sessions(SeedScenario.HighVariability, seed)).Count.ShouldBeGreaterThanOrEqualTo(5);
    }

    [Theory]
    [InlineData(SeedScenario.Stable)]
    [InlineData(SeedScenario.MissingDays)]
    public void CalmScenarios_OnTheDefaultSeed_RaiseNoRuleAlerts(SeedScenario scenario)
    {
        // Pinned to the default seed: other seeds can contain chance outliers (ADR 0015, "chance tail" of the 2.5-sigma rule).
        var sessions = SeedSeries.Sessions(scenario);

        DayIndexes(Critical(), sessions).ShouldBeEmpty();
        DayIndexes(Streak(), sessions).ShouldBeEmpty();
        DayIndexes(Jump(), sessions).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(SeedScenario.Stable)]
    [InlineData(SeedScenario.RisingTrend)]
    [InlineData(SeedScenario.SingleSpike)]
    [InlineData(SeedScenario.LevelShift)]
    [InlineData(SeedScenario.HighVariability)]
    [InlineData(SeedScenario.MissingDays)]
    [InlineData(SeedScenario.CriticalReading)]
    public void EveryDetector_ProducesStableDedupKeysAndNoKeyTwiceInOneRun_BR13(SeedScenario scenario)
    {
        foreach (var seed in Seeds.Several)
        {
            var sessions = SeedSeries.Sessions(scenario, seed);
            var keys = RunKeys(sessions);

            keys.Count.ShouldBe(keys.Distinct(StringComparer.Ordinal).Count(), "a duplicate key would violate UX_Alert_DedupKey");
            RunKeys(sessions).ShouldBe(keys); // identical input, identical keys
        }
    }

    [Theory]
    [InlineData(SeedScenario.RisingTrend)]
    [InlineData(SeedScenario.HighVariability)]
    [InlineData(SeedScenario.LevelShift)]
    public void RerunningOverALaterRange_KeepsTheKeysOfTheOverlap_BR13(SeedScenario scenario)
    {
        var sessions = SeedSeries.Sessions(scenario);
        var service = RuleService(sessions);
        var from = SeedSeries.DayOf(40);
        var to = SeedSeries.DayOf(ScenarioGenerator.Days - 1);

        var wide = Keys(service, SeedSeries.DayOf(20), to);
        var narrow = Keys(service, from, to);

        // Everything the narrow run finds must have the same key as in the wide run; otherwise the second run duplicates alerts.
        narrow.Except(wide).ShouldBeEmpty();
        narrow.ShouldNotBeEmpty();
    }

    private static List<string> RunKeys(IReadOnlyList<SessionSnapshot> sessions) =>
        Keys(RuleService(sessions), SeedSeries.FirstDay, SeedSeries.LastDay);

    private static List<string> Keys(AnalysisService service, DateOnly from, DateOnly to) =>
        [.. service.AnalyzeAsync(SeedSeries.User, from, to, CancellationToken.None).GetAwaiter().GetResult()
            .Anomalies.Select(a => Alert.BuildDedupKey(SeedSeries.User, a))];
}
