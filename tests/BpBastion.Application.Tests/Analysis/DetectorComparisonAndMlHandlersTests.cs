using BpBastion.Application.Analysis;
using BpBastion.Application.Statistics;
using BpBastion.Application.Tests.Fakes;
using BpBastion.Contracts.Analysis;
using BpBastion.Domain.Analysis;
using BpBastion.Domain.Common;
using BpBastion.TestSupport;
using NSubstitute;

namespace BpBastion.Application.Tests.Analysis;

public class DetectorComparisonAndMlHandlersTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 23, 30, 0, TimeSpan.Zero);
    private static readonly DateOnly From = new(2026, 12, 1);
    private static readonly DateOnly To = new(2026, 12, 20);

    private readonly InMemoryAlerts _alerts = new();

    private static AlertDayFlag Flag(int day, string detector, AnomalySeverity severity, int count = 1) =>
        new(new DateOnly(2026, 12, day), new DetectorId(detector), severity, count);

    // ---- Detector comparison ----

    [Fact]
    public async Task Comparison_ListsTheKnownDetectorsAsColumns_EvenWithNoAlerts()
    {
        var view = (await new GetDetectorComparisonHandler(_alerts, StatsLimits.Default)
            .HandleAsync(TestUsers.Owner, From, To, CancellationToken.None)).Value;

        view.Detectors.ShouldBe(["critical-threshold", "elevated-streak", "jump-vs-baseline", "mlnet-spike", "mlnet-changepoint"]);
        view.Days.ShouldBeEmpty();
        view.Totals.ShouldAllBe(t => t.DaysFlagged == 0 && t.Alerts == 0);
    }

    [Fact]
    public async Task Comparison_GroupsByDay_TakesTheHighestSeverityAndSumsAlerts()
    {
        _alerts.DayFlags.AddRange(
        [
            Flag(10, "jump-vs-baseline", AnomalySeverity.Info, 1),
            Flag(10, "jump-vs-baseline", AnomalySeverity.Warning, 2),
            Flag(10, "mlnet-spike", AnomalySeverity.Info),
            Flag(5, "critical-threshold", AnomalySeverity.Critical),
        ]);

        var view = (await new GetDetectorComparisonHandler(_alerts, StatsLimits.Default)
            .HandleAsync(TestUsers.Owner, From, To, CancellationToken.None)).Value;

        view.Days.Select(d => d.Date.Day).ShouldBe([5, 10]); // ordered by date
        var tenth = view.Days[1].Detectors;
        tenth["jump-vs-baseline"].ShouldBe(new DetectorDayCell(AnomalySeverity.Warning, 3));
        tenth["mlnet-spike"].Alerts.ShouldBe(1);
        view.Totals.Single(t => t.DetectorId == "jump-vs-baseline").ShouldBe(new DetectorTotals("jump-vs-baseline", 1, 3));
        view.Totals.Single(t => t.DetectorId == "critical-threshold").DaysFlagged.ShouldBe(1);
        view.Totals.Single(t => t.DetectorId == "elevated-streak").Alerts.ShouldBe(0);
    }

    [Fact]
    public async Task Comparison_UnknownDetectorsAreAppendedInAlphabeticalOrder()
    {
        _alerts.DayFlags.AddRange([Flag(3, "zeta-detector", AnomalySeverity.Info), Flag(4, "alpha-detector", AnomalySeverity.Info)]);

        var view = (await new GetDetectorComparisonHandler(_alerts, StatsLimits.Default)
            .HandleAsync(TestUsers.Owner, From, To, CancellationToken.None)).Value;

        view.Detectors.TakeLast(2).ShouldBe(["alpha-detector", "zeta-detector"]);
    }

    [Fact]
    public async Task Comparison_InvertedRange_IsRejected()
    {
        var result = await new GetDetectorComparisonHandler(_alerts, StatsLimits.Default)
            .HandleAsync(TestUsers.Owner, To, From, CancellationToken.None);

        result.Error.ShouldBe(StatsErrors.RangeInverted);
    }

    // ---- ML analysis request ----

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    [InlineData(366)]
    public async Task RequestMlAnalysis_DaysOutsideTheLimit_IsRejectedAndNothingQueued(int days)
    {
        var requests = Substitute.For<IAnalysisRequests>();
        var handler = new RequestMlAnalysisHandler(requests, new AnalysisOptions(), new FakeClock(Now));

        var result = await handler.HandleAsync(TestUsers.Owner, days, CancellationToken.None);

        result.Error.Code.ShouldBe("analysis.invalid_days");
        await requests.DidNotReceiveWithAnyArgs().EnqueueAsync(default, default, default, default);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(365, 365)]
    [InlineData(null, 30)] // the configured default EvaluationDays
    public async Task RequestMlAnalysis_QueuesTheRangeEndingTomorrowUtc(int? requested, int expectedDays)
    {
        var requests = Substitute.For<IAnalysisRequests>();
        var handler = new RequestMlAnalysisHandler(requests, new AnalysisOptions(), new FakeClock(Now));

        var accepted = (await handler.HandleAsync(TestUsers.Owner, requested, CancellationToken.None)).Value;

        accepted.To.ShouldBe(new DateOnly(2026, 12, 21)); // tomorrow (UTC) so every time zone's "today" is covered
        (accepted.To.DayNumber - accepted.From.DayNumber + 1).ShouldBe(expectedDays);
        await requests.Received(1).EnqueueAsync(accepted.RequestId, TestUsers.Owner, new MlAnalysisRange(accepted.From, accepted.To), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task NightlyBatch_AsksForCandidatesWithTheTrainingLookbackAndDispatchesThem()
    {
        var candidates = Substitute.For<IMlBatchCandidates>();
        var dispatcher = Substitute.For<IMlAnalysisDispatcher>();
        var users = new List<UserId> { TestUsers.Owner, TestUsers.Stranger };
        candidates.FindAsync(default, default, default, default).ReturnsForAnyArgs(users);
        dispatcher.EnqueueAsync(default!, default, default!, default, default).ReturnsForAnyArgs(2);
        var options = new AnalysisOptions();
        var handler = new EnqueueMlAnalysisBatchHandler(candidates, dispatcher, options, new FakeClock(Now));

        var queued = await handler.HandleAsync(CancellationToken.None);

        queued.ShouldBe(2);
        var range = MlAnalysisRange.Last(Now, options.Ml.EvaluationDays);
        await candidates.Received(1).FindAsync(range.From.AddDays(-30), range, 30, Arg.Any<CancellationToken>());
        await dispatcher.Received(1).EnqueueAsync(users, range, AnalysisTriggers.Nightly, Now, Arg.Any<CancellationToken>());
    }

    [Fact]
    public void MlAnalysisRange_SingleDay_IsTomorrowOnly()
    {
        var range = MlAnalysisRange.Last(Now, 1);

        range.From.ShouldBe(range.To);
        Should.Throw<ArgumentOutOfRangeException>(() => MlAnalysisRange.Last(Now, 0));
    }
}
