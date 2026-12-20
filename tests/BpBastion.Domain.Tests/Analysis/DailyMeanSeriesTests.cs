using BpBastion.Domain.Analysis;
using BpBastion.Domain.Measurements;
using static BpBastion.Domain.Tests.Analysis.SessionBuilder;

namespace BpBastion.Domain.Tests.Analysis;

public class DailyMeanSeriesTests
{
    [Fact]
    public void Build_NoSessions_YieldsNoSegments()
    {
        DailyMeanSeries.Build([], maxGapDays: 3).ShouldBeEmpty();
    }

    [Fact]
    public void Build_DayMeanIsTheMeanOfAllReadingsOfTheDay_NotOfSessionMeans()
    {
        var sessions = new List<SessionSnapshot>
        {
            Session(Start, Slot.Morning, (120, 80), (120, 80)),
            Session(Start, Slot.Evening, (150, 90)),
        };

        var point = DailyMeanSeries.Build(sessions, 3).ShouldHaveSingleItem().Points.ShouldHaveSingleItem();

        point.Systolic.ShouldBe(130.0, 1e-9);
        point.Interpolated.ShouldBeFalse();
    }

    [Fact]
    public void Build_ShortGap_IsFilledByLinearInterpolation()
    {
        // 100 on day 0, 130 on day 3 (gap of 2 days): 110 and 120 in between.
        var sessions = new List<SessionSnapshot>
        {
            Session(Start, Slot.Morning, (100, 70)),
            Session(Start.AddDays(3), Slot.Morning, (130, 80)),
        };

        var segment = DailyMeanSeries.Build(sessions, maxGapDays: 2).ShouldHaveSingleItem();

        segment.Points.Select(p => p.Systolic).ShouldBe([100.0, 110.0, 120.0, 130.0]);
        segment.Points.Select(p => p.Interpolated).ShouldBe([false, true, true, false]);
        segment.MeasuredDays.ShouldBe(2);
        segment.InterpolatedDays.ShouldBe(2);
    }

    [Fact]
    public void Build_GapLongerThanTheMaximum_SplitsTheSeries()
    {
        var sessions = new List<SessionSnapshot>
        {
            Session(Start, Slot.Morning, (100, 70)),
            Session(Start.AddDays(1), Slot.Morning, (101, 70)),
            Session(Start.AddDays(5), Slot.Morning, (130, 80)), // 3 missing days in between
        };

        var segments = DailyMeanSeries.Build(sessions, maxGapDays: 2);

        segments.Count.ShouldBe(2);
        segments[0].Points.Count.ShouldBe(2);
        segments[1].Points.ShouldHaveSingleItem().Systolic.ShouldBe(130.0);
    }

    [Fact]
    public void Build_GapExactlyTheMaximum_IsInterpolatedNotSplit()
    {
        var sessions = new List<SessionSnapshot>
        {
            Session(Start, Slot.Morning, (100, 70)),
            Session(Start.AddDays(4), Slot.Morning, (140, 80)), // 3 missing days
        };

        DailyMeanSeries.Build(sessions, maxGapDays: 3).ShouldHaveSingleItem().Points.Count.ShouldBe(5);
    }

    [Fact]
    public void Build_UnorderedInput_IsOrderedByDate()
    {
        var sessions = new List<SessionSnapshot>
        {
            Session(Start.AddDays(1), Slot.Morning, (110, 70)),
            Session(Start, Slot.Morning, (100, 70)),
        };

        DailyMeanSeries.Build(sessions, 3).Single().Points.Select(p => p.Date).ShouldBe([Start, Start.AddDays(1)]);
    }

    [Fact]
    public void Build_NegativeMaxGap_Throws()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => DailyMeanSeries.Build([], -1));
    }
}
