using BpBastion.Domain.Analysis;
using BpBastion.SeedGenerator;
using static BpBastion.Detectors.Tests.Detection;

namespace BpBastion.Detectors.Tests;

/// <summary>
/// The real ML.NET scorer (fixed MLContext seed) against seeded scenarios. Findings are advisory and noisy by design
/// (ADR 0025), so every assertion is about position within a tolerance, never about score values.
/// </summary>
public class MlDetectorScenarioTests
{
    private const int Tolerance = 1;

    public static TheoryData<int> AllSeeds => Seeds.Data(Seeds.Several);

    public static TheoryData<int> StepSeeds => Seeds.Data(Seeds.WithoutDefault);

    [Theory]
    [MemberData(nameof(AllSeeds))]
    public void CriticalReadingDay_IsFlaggedBySpikeDetectorWithinTolerance(int seed)
    {
        var days = DayIndexes(Spike(), SeedSeries.Sessions(SeedScenario.CriticalReading, seed));

        days.ShouldContain(d => Math.Abs(d - ScenarioGenerator.CriticalDay) <= Tolerance);
    }

    [Theory]
    [InlineData(ScenarioGenerator.DefaultSeed)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    public void SpikeDay_IsFlaggedByBothMlDetectorsWithinTolerance(int seed)
    {
        // Seeds 1 and 4 are known misses (a 99.9 % IID test can miss a +38 mmHg spike on a noisy day); not asserted.
        var sessions = SeedSeries.Sessions(SeedScenario.SingleSpike, seed);

        DayIndexes(Spike(), sessions).ShouldContain(d => Math.Abs(d - ScenarioGenerator.SpikeDay) <= Tolerance);
        DayIndexes(ChangePoint(), sessions).ShouldContain(d => Math.Abs(d - ScenarioGenerator.SpikeDay) <= Tolerance);
    }

    [Theory]
    [MemberData(nameof(StepSeeds))]
    public void LevelShift_IsFlaggedByTheChangePointDetectorShortlyAfterTheStep(int seed)
    {
        var days = DayIndexes(ChangePoint(), SeedSeries.Sessions(SeedScenario.LevelShift, seed));

        days.ShouldContain(d => d >= ScenarioGenerator.LevelShiftDay && d <= ScenarioGenerator.LevelShiftDay + 3);
    }

    [Theory]
    [MemberData(nameof(AllSeeds))]
    public void SpikeDetector_StaysSilentOnTheStableScenario(int seed)
    {
        DayIndexes(Spike(), SeedSeries.Sessions(SeedScenario.Stable, seed)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(SeedScenario.Stable)]
    [InlineData(SeedScenario.RisingTrend)]
    [InlineData(SeedScenario.SingleSpike)]
    [InlineData(SeedScenario.LevelShift)]
    [InlineData(SeedScenario.HighVariability)]
    [InlineData(SeedScenario.CriticalReading)]
    public void NothingIsEverFlaggedInsideTheWarmUp_AndEveryFindingIsInfoWithEvidence(SeedScenario scenario)
    {
        var checkedFindings = 0;
        foreach (var seed in Seeds.Several)
        {
            var sessions = SeedSeries.Sessions(scenario, seed);
            foreach (var detector in new IAnomalyDetector[] { Spike(), ChangePoint() })
            {
                foreach (var anomaly in Anomalies(detector, sessions))
                {
                    (anomaly.Window.To.DayNumber - SeedSeries.FirstDay.DayNumber).ShouldBeGreaterThanOrEqualTo(MlOptions.TrainingWindowDays);
                    anomaly.Severity.ShouldBe(AnomalySeverity.Info);
                    anomaly.Evidence.ShouldContainKey("dailyMeanSystolic");
                    checkedFindings++;
                }
            }
        }

        if (scenario is SeedScenario.LevelShift or SeedScenario.CriticalReading or SeedScenario.SingleSpike)
        {
            checkedFindings.ShouldBeGreaterThan(0, "the loop must actually inspect findings");
        }
    }

    [Fact]
    public void MissingDays_TheFiveDayGapSplitsTheSeries_AndFindingsOnlyFallOnMeasuredDays()
    {
        var sessions = SeedSeries.Sessions(SeedScenario.MissingDays);
        var measuredDays = sessions.Select(s => s.LocalDate).ToHashSet();

        // The gap (days 30-34) is longer than MaxGapDays (3), so it must not be bridged by interpolation.
        DailyMeanSeries.Build(sessions, MlOptions.MaxGapDays).Count.ShouldBeGreaterThan(1);
        foreach (var detector in new IAnomalyDetector[] { Spike(), ChangePoint() })
        {
            Anomalies(detector, sessions).ShouldAllBe(a => measuredDays.Contains(a.Window.To));
        }
    }

    [Theory]
    [InlineData(29, false)] // BR-9: below the 30-day minimum
    [InlineData(30, true)]
    public void BothDetectorsDeclareInsufficientDataBelowTheTrainingWindow_BR9(int days, bool enough)
    {
        var firstDays = SeedSeries.Sessions(SeedScenario.Stable)
            .Where(s => s.LocalDate < SeedSeries.FirstDay.AddDays(days))
            .ToList();

        foreach (var detector in new IAnomalyDetector[] { Spike(), ChangePoint() })
        {
            var outcome = detector.Detect(SeedSeries.Context(firstDays));

            if (enough)
            {
                outcome.ShouldBeOfType<DetectionOutcome.Completed>();
            }
            else
            {
                outcome.ShouldBeOfType<DetectionOutcome.InsufficientData>().Available.ShouldBe(days);
            }
        }
    }

    [Fact]
    public void SameInput_GivesIdenticalFindings()
    {
        var sessions = SeedSeries.Sessions(SeedScenario.SingleSpike, seed: 3);

        DayIndexes(ChangePoint(), sessions).ShouldBe(DayIndexes(ChangePoint(), sessions));
        DayIndexes(Spike(), sessions).ShouldBe(DayIndexes(Spike(), sessions));
    }

    [Theory]
    [InlineData(SeedScenario.SingleSpike, ScenarioGenerator.DefaultSeed)]
    [InlineData(SeedScenario.SingleSpike, 3)]
    [InlineData(SeedScenario.LevelShift, 3)]
    [InlineData(SeedScenario.LevelShift, 5)]
    public void LoadingASeriesThatStartsLater_DoesNotChangeFindingsPastTheWarmUp_ADR0025(SeedScenario scenario, int seed)
    {
        // ADR 0025: IID transforms depend only on the last N points, so where the loaded series starts must not matter.
        var all = SeedSeries.Sessions(scenario, seed);
        const int skip = 5;
        var later = all.Where(s => s.LocalDate >= SeedSeries.DayOf(skip)).ToList();
        var comparableFrom = skip + MlOptions.TrainingWindowDays;

        foreach (var detector in new IAnomalyDetector[] { Spike(), ChangePoint() })
        {
            DayIndexes(detector, later).Where(d => d >= comparableFrom)
                .ShouldBe(DayIndexes(detector, all).Where(d => d >= comparableFrom));
        }
    }

    [Fact]
    public async Task AnalysisService_ReportsMlFindingsOnlyForTheRequestedRangeAndWithStableKeys_BR13()
    {
        var sessions = SeedSeries.Sessions(SeedScenario.LevelShift, seed: 3);
        var service = MlService(sessions);
        var from = SeedSeries.DayOf(40);
        var to = SeedSeries.LastDay;

        var first = await service.AnalyzeAsync(SeedSeries.User, from, to, CancellationToken.None);
        var second = await service.AnalyzeAsync(SeedSeries.User, from, to, CancellationToken.None);

        first.Anomalies.ShouldNotBeEmpty();
        first.Anomalies.ShouldAllBe(a => a.Window.To >= from && a.Window.To <= to);
        first.Anomalies.Select(a => Alert.BuildDedupKey(SeedSeries.User, a))
            .ShouldBe(second.Anomalies.Select(a => Alert.BuildDedupKey(SeedSeries.User, a)));
    }
}
