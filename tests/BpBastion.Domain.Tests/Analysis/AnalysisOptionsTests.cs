using BpBastion.Domain.Analysis;

namespace BpBastion.Domain.Tests.Analysis;

public class AnalysisOptionsTests
{
    [Fact]
    public void Defaults_AreValid()
    {
        new AnalysisOptions().Validate().ShouldBeEmpty();
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(20, true)]
    [InlineData(21, false)]
    public void StreakLength_Bounds(int length, bool valid)
    {
        var options = new AnalysisOptions { ElevatedStreak = new ElevatedStreakOptions { Length = length } };

        options.Validate().Count.ShouldBe(valid ? 0 : 1);
    }

    [Theory]
    [InlineData(6, false)]
    [InlineData(7, true)]
    [InlineData(60, true)]
    [InlineData(61, false)]
    public void BaselineDays_Bounds(int days, bool valid)
    {
        var options = new AnalysisOptions
        {
            JumpVsBaseline = new JumpVsBaselineOptions { BaselineDays = days, MinimumSessions = 7 },
        };

        options.Validate().Any(e => e.Contains("BaselineDays", StringComparison.Ordinal)).ShouldBe(!valid);
    }

    [Fact]
    public void MinimumSessions_CannotExceedTwiceTheBaselineDays()
    {
        var options = new AnalysisOptions
        {
            JumpVsBaseline = new JumpVsBaselineOptions { BaselineDays = 7, MinimumSessions = 15 },
        };

        options.Validate().ShouldHaveSingleItem().ShouldContain("MinimumSessions");
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(10, true)]
    [InlineData(10.1, false)]
    public void ZScoreThreshold_Bounds(double z, bool valid)
    {
        var options = new AnalysisOptions { JumpVsBaseline = new JumpVsBaselineOptions { ZScoreThreshold = (decimal)z } };

        options.Validate().Any(e => e.Contains("ZScoreThreshold", StringComparison.Ordinal)).ShouldBe(!valid);
    }

    [Fact]
    public void ContextDays_IsTheLargerOfBaselineAndHalfTheStreakPlusTwo()
    {
        var wide = new AnalysisOptions { ElevatedStreak = new ElevatedStreakOptions { Length = 20 }, JumpVsBaseline = new JumpVsBaselineOptions { BaselineDays = 7 } };

        new AnalysisOptions().ContextDays.ShouldBe(14);
        wide.ContextDays.ShouldBe(12); // 20 / 2 + 2 beats 7
    }

    [Fact]
    public void MlOptions_ValidationReportsEachBrokenRule()
    {
        var ml = new MlDetectionOptions
        {
            TrainingWindowDays = 13,
            MaxGapDays = 15,
            EvaluationDays = 366,
            Spike = new MlSpikeOptions { Confidence = 50, PValueHistoryLength = 4 },
            ChangePoint = new MlChangePointOptions { Confidence = 100, ChangeHistoryLength = 3 },
        };

        ml.Validate().Count.ShouldBe(7);
        new MlDetectionOptions().Validate().ShouldBeEmpty();
    }

    [Fact]
    public void MlOptions_HistoryLongerThanTheTrainingWindow_IsRejected()
    {
        var ml = new MlDetectionOptions { TrainingWindowDays = 20, Spike = new MlSpikeOptions { PValueHistoryLength = 21 } };

        ml.Validate().ShouldHaveSingleItem().ShouldContain("PValueHistoryLength");
    }
}
