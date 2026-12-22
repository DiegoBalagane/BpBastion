using BpBastion.Application.Analysis;
using BpBastion.Application.Tests.Fakes;
using BpBastion.Domain.Analysis;
using BpBastion.Domain.Common;
using BpBastion.Domain.Measurements;
using BpBastion.Domain.Settings;
using BpBastion.TestSupport;

namespace BpBastion.Application.Tests.Analysis;

public class RunAnalysisAndListenerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Day = new(2026, 12, 19);

    private readonly FakeClock _clock = new(Now);
    private readonly InMemoryAlerts _alerts = new();
    private readonly AnalysisOptions _options = new();

    private static SessionSnapshot CriticalSession(DateOnly day, Slot slot) => new(
        day,
        slot,
        [BloodPressure.Create(190, 100).Value],
        new DateTimeOffset(day.Year, day.Month, day.Day, 7, 0, 0, TimeSpan.Zero));

    private (RunAnalysisHandler Handler, SpyHistory History) Build(params SessionSnapshot[] sessions)
    {
        var history = new SpyHistory(sessions);
        var service = new AnalysisService(history, [new CriticalThresholdDetector()], _options, _clock);
        return (new RunAnalysisHandler(service, _alerts, _options, _clock), history);
    }

    [Fact]
    public async Task Run_RaisesAnAlertPerFindingAndReconcilesWithTheirKeys()
    {
        var (handler, _) = Build(CriticalSession(Day, Slot.Morning), CriticalSession(Day, Slot.Evening));

        var summary = await handler.HandleAsync(TestUsers.Owner, Day, Day, CancellationToken.None);

        summary.Findings.ShouldBe(2);
        summary.NewAlerts.ShouldBe(2);
        summary.SkippedDetectors.ShouldBe(0);
        var reconciliation = _alerts.Reconciliations.ShouldHaveSingleItem();
        reconciliation.Evaluated.ShouldBe([CriticalThresholdDetector.DetectorIdValue]);
        reconciliation.Found.Count.ShouldBe(2);
        reconciliation.Found.ShouldAllBe(k => k.StartsWith(TestUsers.Owner.Value.ToString("N"), StringComparison.Ordinal));
    }

    [Fact]
    public async Task Run_Twice_DoesNotDuplicateAlerts_BR13()
    {
        var (handler, _) = Build(CriticalSession(Day, Slot.Morning));

        var first = await handler.HandleAsync(TestUsers.Owner, Day, Day, CancellationToken.None);
        var second = await handler.HandleAsync(TestUsers.Owner, Day, Day, CancellationToken.None);

        first.NewAlerts.ShouldBe(1);
        second.Findings.ShouldBe(1);
        second.NewAlerts.ShouldBe(0);
    }

    [Fact]
    public async Task Run_DetectorRanAndFoundNothing_IsReportedAsEvaluated_SoItsStaleAlertsAreSuperseded_BR14()
    {
        var normal = CriticalSession(Day, Slot.Morning) with { Readings = [BloodPressure.Create(120, 78).Value] };
        var (handler, _) = Build(normal);

        var summary = await handler.HandleAsync(TestUsers.Owner, Day, Day, CancellationToken.None);

        summary.Findings.ShouldBe(0);
        summary.SkippedDetectors.ShouldBe(0);
        var reconciliation = _alerts.Reconciliations.ShouldHaveSingleItem();
        reconciliation.Evaluated.ShouldBe([CriticalThresholdDetector.DetectorIdValue]);
        reconciliation.Found.ShouldBeEmpty();
    }

    [Fact]
    public async Task Run_WithoutEnoughData_DoesNotReportTheSkippedDetectorAsEvaluated_BR9()
    {
        var service = new AnalysisService(
            new SpyHistory([]), [new ElevatedStreakDetector(_options.ElevatedStreak)], _options, _clock);
        var handler = new RunAnalysisHandler(service, _alerts, _options, _clock);

        var summary = await handler.HandleAsync(TestUsers.Owner, Day, Day, CancellationToken.None);

        summary.Findings.ShouldBe(0);
        // elevated-streak needs three sessions: with none it is skipped, so it must not be reported as evaluated.
        summary.SkippedDetectors.ShouldBe(1);
        _alerts.Reconciliations.ShouldHaveSingleItem().Evaluated.ShouldBeEmpty();
    }

    [Fact]
    public async Task Run_AfterTheLastReadingIsGone_StillEvaluatesTheCriticalDetector()
    {
        var (handler, _) = Build();

        var summary = await handler.HandleAsync(TestUsers.Owner, Day, Day, CancellationToken.None);

        summary.SkippedDetectors.ShouldBe(0);
        _alerts.Reconciliations.ShouldHaveSingleItem().Evaluated.ShouldBe([CriticalThresholdDetector.DetectorIdValue]);
    }

    [Fact]
    public async Task HandleChange_AnalysesFromTheChangedDayThroughTheContextWindow()
    {
        var (handler, history) = Build(CriticalSession(Day, Slot.Morning));

        await handler.HandleChangeAsync(TestUsers.Owner, Day, CancellationToken.None);

        var reconciliation = _alerts.Reconciliations.ShouldHaveSingleItem();
        reconciliation.From.ShouldBe(Day);
        reconciliation.To.ShouldBe(Day.AddDays(_options.ContextDays));
        history.Users.ShouldBe([TestUsers.Owner]);
    }

    // ---- Listener + gate ----

    [Fact]
    public async Task Listener_ReadingRecorded_RunsAnalysisForThatUserAndDate()
    {
        var (handler, history) = Build(CriticalSession(Day, Slot.Morning));
        var listener = new AnalysisEventListener(handler, new AnalysisGate());

        await listener.OnAsync(RecordedEvent(), CancellationToken.None);

        history.Users.ShouldBe([TestUsers.Owner]);
        _alerts.Reconciliations.ShouldHaveSingleItem().From.ShouldBe(Day);
    }

    [Fact]
    public async Task Listener_CorrectedAndRemoved_AlsoRunAnalysis()
    {
        var (handler, history) = Build();
        var listener = new AnalysisEventListener(handler, new AnalysisGate());
        var corrected = new ReadingCorrected(
            TestUsers.Owner, new MeasurementDayId(Guid.NewGuid()), Day, new ReadingId(Guid.NewGuid()), Slot.Morning,
            BloodPressureAverage.Of([new ReadingValues(BloodPressure.Create(120, 80).Value)]));
        var removed = new ReadingRemoved(
            TestUsers.Owner, new MeasurementDayId(Guid.NewGuid()), Day, new ReadingId(Guid.NewGuid()), Slot.Morning, null);

        await listener.OnAsync(corrected, CancellationToken.None);
        await listener.OnAsync(removed, CancellationToken.None);

        history.Users.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Listener_WhileTheGateIsSuspended_DoesNothing_AndResumesAfterDispose()
    {
        var (handler, history) = Build(CriticalSession(Day, Slot.Morning));
        var gate = new AnalysisGate();
        var listener = new AnalysisEventListener(handler, gate);

        using (gate.Suspend())
        {
            await listener.OnAsync(RecordedEvent(), CancellationToken.None);
            history.Users.ShouldBeEmpty();
        }

        await listener.OnAsync(RecordedEvent(), CancellationToken.None);
        history.Users.Count.ShouldBe(1);
    }

    [Fact]
    public void Gate_NestedSuspensions_NeedEveryScopeDisposed_AndDisposeIsIdempotent()
    {
        var gate = new AnalysisGate();
        var outer = gate.Suspend();
        var inner = gate.Suspend();

        inner.Dispose();
        inner.Dispose(); // a second dispose must not release the outer scope too
        gate.IsSuspended.ShouldBeTrue();

        outer.Dispose();
        gate.IsSuspended.ShouldBeFalse();
    }

    private static ReadingRecorded RecordedEvent() => new(
        TestUsers.Owner,
        new MeasurementDayId(Guid.NewGuid()),
        Day,
        new ReadingId(Guid.NewGuid()),
        Slot.Morning,
        BloodPressureAverage.Of([new ReadingValues(BloodPressure.Create(190, 100).Value)]),
        Now,
        IsBackfilled: false);

    private sealed class SpyHistory(IReadOnlyList<SessionSnapshot> sessions) : IMeasurementHistory
    {
        public List<UserId> Users { get; } = [];

        public Task<HistoryWindow> LoadAsync(UserId userId, DateOnly rangeStart, DateOnly rangeEnd, CancellationToken cancellationToken)
        {
            Users.Add(userId);
            return Task.FromResult(new HistoryWindow(sessions, ThresholdProfile.Default, false));
        }
    }
}
