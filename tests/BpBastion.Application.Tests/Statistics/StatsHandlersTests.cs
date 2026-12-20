using BpBastion.Application.Measurements;
using BpBastion.Application.Statistics;
using BpBastion.Application.Tests.Fakes;
using BpBastion.Domain.Common;
using NSubstitute;

namespace BpBastion.Application.Tests.Statistics;

public class StatsHandlersTests
{
    private static readonly DateOnly From = new(2026, 12, 1);
    private static readonly StatsLimits Limits = new(30);

    private readonly IHistoryQuery _history = Substitute.For<IHistoryQuery>();
    private readonly IStatsQuery _stats = Substitute.For<IStatsQuery>();

    private static StatsRangeQuery Range(DateOnly from, DateOnly to) => new(TestUsers.Owner, from, to);

    /// <summary>Runs the same range through all three handlers; every one must apply the same validation.</summary>
    private async Task<Error?[]> ErrorsFor(StatsRangeQuery query)
    {
        var history = await new GetHistoryHandler(_history, Limits).HandleAsync(query, CancellationToken.None);
        var summary = await new GetStatsSummaryHandler(_stats, Limits).HandleAsync(query, CancellationToken.None);
        var variability = await new GetVariabilityHandler(_stats, Limits).HandleAsync(query, CancellationToken.None);
        return [history.IsFailure ? history.Error : null, summary.IsFailure ? summary.Error : null, variability.IsFailure ? variability.Error : null];
    }

    [Fact]
    public async Task InvertedRange_IsRejectedByEveryHandler_BeforeTheDatabase()
    {
        var errors = await ErrorsFor(Range(From.AddDays(1), From));

        errors.ShouldAllBe(e => e == StatsErrors.RangeInverted);
        await _history.DidNotReceiveWithAnyArgs().GetAsync(default, default, default, default);
        await _stats.DidNotReceiveWithAnyArgs().GetSummaryAsync(default, default, default, default);
        await _stats.DidNotReceiveWithAnyArgs().GetVariabilityAsync(default, default, default, default);
    }

    [Fact]
    public async Task RangeOfExactlyTheMaximumLength_IsAccepted_OneDayMoreIsRejected()
    {
        (await ErrorsFor(Range(From, From.AddDays(29)))).ShouldAllBe(e => e == null);

        var tooLong = await ErrorsFor(Range(From, From.AddDays(30)));

        tooLong.ShouldAllBe(e => e != null && e.Code == "stats.range_too_long");
        tooLong[0]!.Description.ShouldContain("30");
    }

    [Fact]
    public async Task SingleDayRange_IsAccepted()
    {
        (await ErrorsFor(Range(From, From))).ShouldAllBe(e => e == null);
    }

    [Theory]
    [InlineData(1999, 12, 31, 2026, 12, 1)]
    [InlineData(2026, 12, 1, 2101, 1, 1)]
    [InlineData(2101, 1, 1, 2101, 1, 2)]
    public async Task DatesOutsideTheSupportedWindow_AreRejected(int fy, int fm, int fd, int ty, int tm, int td)
    {
        var errors = await ErrorsFor(Range(new DateOnly(fy, fm, fd), new DateOnly(ty, tm, td)));

        errors.ShouldAllBe(e => e == StatsErrors.DateOutOfRange);
    }

    [Fact]
    public async Task DateBoundsOfTheSupportedWindow_AreInclusive()
    {
        var limits = new StatsLimits(int.MaxValue);
        var handler = new GetHistoryHandler(_history, limits);

        var result = await handler.HandleAsync(
            Range(MeasurementRequestErrors.EarliestDate, MeasurementRequestErrors.LatestDate), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task ValidRange_ForwardsTheCallersIdAndRangeToThePorts()
    {
        var historyView = new HistoryView(From, From.AddDays(2), [], []);
        _history.GetAsync(TestUsers.Owner, From, From.AddDays(2), Arg.Any<CancellationToken>()).Returns(historyView);

        var result = await new GetHistoryHandler(_history, Limits).HandleAsync(Range(From, From.AddDays(2)), CancellationToken.None);

        result.Value.ShouldBeSameAs(historyView);
    }

    [Fact]
    public void DefaultLimit_CoversFiveYears()
    {
        StatsLimits.Default.MaxRangeDays.ShouldBe(1827);
    }
}
