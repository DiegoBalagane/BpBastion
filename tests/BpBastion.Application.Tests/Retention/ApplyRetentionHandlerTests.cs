using BpBastion.Application.Reports;
using BpBastion.Application.Retention;
using BpBastion.Application.Tests.Fakes;
using BpBastion.TestSupport;
using NSubstitute;

namespace BpBastion.Application.Tests.Retention;

public class ApplyRetentionHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 2, 30, 0, TimeSpan.Zero);

    private readonly FakeClock _clock = new(Now);
    private readonly IRetentionStore _store = Substitute.For<IRetentionStore>();
    private readonly IReportStorage _storage = Substitute.For<IReportStorage>();

    private ApplyRetentionHandler Handler(RetentionOptions options) => new(_store, _storage, options, _clock);

    [Fact]
    public async Task DeletesBothFilesBeforeTheRow_OfReportsOlderThanThePeriod()
    {
        var report = new ExpiredReport(Guid.NewGuid(), TestUsers.Owner);
        _store.FindExpiredReportsAsync(Now.AddDays(-90), 200, Arg.Any<CancellationToken>()).Returns([report]);
        _store.DeleteReportsAsync(default!, default).ReturnsForAnyArgs(1);
        _store.DeleteRemindersSentBeforeAsync(Now.AddDays(-30), Arg.Any<CancellationToken>()).Returns(4);

        var summary = await Handler(new RetentionOptions()).HandleAsync(CancellationToken.None);

        summary.ShouldBe(new RetentionSummary(1, 4));
        var key = report.ReportId.ToString("N");
        Received.InOrder(() =>
        {
            _storage.DeleteAsync(TestUsers.Owner, key, ReportArtifact.Pdf, Arg.Any<CancellationToken>());
            _storage.DeleteAsync(TestUsers.Owner, key, ReportArtifact.Data, Arg.Any<CancellationToken>());
            _store.DeleteReportsAsync(Arg.Is<IReadOnlyList<Guid>>(ids => ids.Single() == report.ReportId), Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task ContinuesWhileTheBatchIsFull()
    {
        var first = new ExpiredReport(Guid.NewGuid(), TestUsers.Owner);
        var second = new ExpiredReport(Guid.NewGuid(), TestUsers.Owner);
        _store.FindExpiredReportsAsync(default, default, default).ReturnsForAnyArgs(
            _ => Task.FromResult<IReadOnlyList<ExpiredReport>>([first]),
            _ => Task.FromResult<IReadOnlyList<ExpiredReport>>([second]),
            _ => Task.FromResult<IReadOnlyList<ExpiredReport>>([]));
        _store.DeleteReportsAsync(default!, default).ReturnsForAnyArgs(1);

        var summary = await Handler(new RetentionOptions { BatchSize = 1 }).HandleAsync(CancellationToken.None);

        summary.Reports.ShouldBe(2);
    }

    [Fact]
    public async Task ZeroDays_KeepsEverything()
    {
        var summary = await Handler(new RetentionOptions { ReportDays = 0, ReminderSentDays = 0 }).HandleAsync(CancellationToken.None);

        summary.ShouldBe(new RetentionSummary(0, 0));
        _store.ReceivedCalls().ShouldBeEmpty();
        _storage.ReceivedCalls().ShouldBeEmpty();
    }

    [Theory]
    [InlineData(-1, 30, false)]
    [InlineData(90, 6, false)]
    [InlineData(90, 7, true)]
    [InlineData(0, 0, true)]
    public void Options_AreRangeChecked(int reportDays, int reminderDays, bool valid) =>
        (new RetentionOptions { ReportDays = reportDays, ReminderSentDays = reminderDays }.Validate().Count == 0).ShouldBe(valid);
}
