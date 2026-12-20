using BpBastion.Application.Measurements;
using BpBastion.Application.Settings;
using BpBastion.Application.Tests.Fakes;
using BpBastion.Domain.Common;
using BpBastion.Domain.Measurements;
using BpBastion.TestSupport;

namespace BpBastion.Application.Tests.Measurements;

public class RecordReadingHandlerTests
{
    // 10:30 UTC on 2026-12-20 = 11:30 in Europe/Warsaw (CET, UTC+1).
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 10, 30, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 20);

    private readonly FakeClock _clock = new(Now);
    private readonly InMemoryMeasurementDays _days = new();
    private readonly CountingUnitOfWork _unitOfWork = new();
    private readonly RecordingMetrics _metrics = new();

    private RecordReadingHandler Handler(EffectiveUserSettings? settings = null) =>
        new(_days, new StubSettingsReader(settings), _unitOfWork, _metrics, _clock);

    private static RecordReadingCommand Command(
        DateOnly? date = null,
        Slot slot = Slot.Morning,
        int sys = 120,
        int dia = 80,
        int? pulse = null,
        string? note = null,
        UserId? user = null) =>
        new(user ?? TestUsers.Owner, date ?? Today, slot, sys, dia, pulse, note);

    [Fact]
    public async Task Handle_TodaysReading_CreatesTheDayStampsNowAndSavesOnce()
    {
        var result = await Handler().HandleAsync(Command(pulse: 70, note: "calm"), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        result.Value.MeasuredAtUtc.ShouldBe(Now);
        result.Value.IsBackfilled.ShouldBeFalse();
        result.Value.Slot.ShouldBe(Slot.Morning);
        var stored = _days.All.ShouldHaveSingleItem().Sessions.ShouldHaveSingleItem().Readings.ShouldHaveSingleItem();
        stored.Id.ShouldBe(result.Value.ReadingId);
        stored.Pulse!.BeatsPerMinute.ShouldBe(70);
        stored.Note!.Text.ShouldBe("calm");
        _unitOfWork.Saves.ShouldBe(1);
        _metrics.RecordedSlots.ShouldBe(["morning"]);
    }

    [Fact]
    public async Task Handle_SecondReadingOfTheSameDay_ReusesTheDayInsteadOfAddingAnother()
    {
        await Handler().HandleAsync(Command(), CancellationToken.None);

        await Handler().HandleAsync(Command(slot: Slot.Evening), CancellationToken.None);

        var day = _days.All.ShouldHaveSingleItem();
        day.Sessions.Count.ShouldBe(2);
        _unitOfWork.Saves.ShouldBe(2);
    }

    [Fact]
    public async Task Handle_BackfilledDay_UsesTheConfiguredSlotTimeInTheUsersZone()
    {
        var yesterday = Today.AddDays(-1);

        var result = await Handler().HandleAsync(Command(date: yesterday), CancellationToken.None);

        result.Value.IsBackfilled.ShouldBeTrue();
        // 07:00 default morning slot in Warsaw (UTC+1 in December) is 06:00 UTC.
        result.Value.MeasuredAtUtc.ShouldBe(new DateTimeOffset(2026, 12, 19, 6, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public async Task Handle_BackfillInsideADstGap_FallsForwardToAnExistingLocalTime()
    {
        // 2026-03-29 02:30 does not exist in Europe/Warsaw (clocks jump 02:00 -> 03:00).
        var settings = EffectiveUserSettings.Default with { MorningSlotTime = new TimeOnly(2, 30) };
        var clock = new FakeClock(new DateTimeOffset(2026, 4, 2, 10, 0, 0, TimeSpan.Zero));
        var handler = new RecordReadingHandler(_days, new StubSettingsReader(settings), _unitOfWork, _metrics, clock);

        var result = await handler.HandleAsync(Command(date: new DateOnly(2026, 3, 29)), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        // 03:30 CEST (UTC+2) = 01:30 UTC.
        result.Value.MeasuredAtUtc.ShouldBe(new DateTimeOffset(2026, 3, 29, 1, 30, 0, TimeSpan.Zero));
    }

    [Fact]
    public async Task Handle_TomorrowsDate_IsRejectedAsAFutureReading()
    {
        var result = await Handler().HandleAsync(Command(date: Today.AddDays(1)), CancellationToken.None);

        result.Error.ShouldBe(MeasurementErrors.ReadingInFuture);
        _days.All.ShouldBeEmpty();
        _unitOfWork.Saves.ShouldBe(0);
    }

    [Theory]
    [InlineData(1999, 12, 31)]
    [InlineData(2101, 1, 1)]
    public async Task Handle_DateOutsideTheSupportedWindow_IsRejectedBeforeAnyWork(int year, int month, int day)
    {
        var result = await Handler().HandleAsync(Command(date: new DateOnly(year, month, day)), CancellationToken.None);

        result.Error.ShouldBe(MeasurementRequestErrors.DateOutOfRange);
        _unitOfWork.Saves.ShouldBe(0);
    }

    [Fact]
    public async Task Handle_EarliestSupportedDate_IsAccepted()
    {
        var result = await Handler().HandleAsync(Command(date: MeasurementRequestErrors.EarliestDate), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        result.Value.IsBackfilled.ShouldBeTrue();
    }

    [Fact]
    public async Task Handle_LatestSupportedDate_PassesTheWindowCheckAndFailsOnlyAsFuture()
    {
        var result = await Handler().HandleAsync(Command(date: MeasurementRequestErrors.LatestDate), CancellationToken.None);

        result.Error.ShouldBe(MeasurementErrors.ReadingInFuture);
    }

    [Theory]
    [InlineData(300, 80, "measurement.systolic_out_of_range")]
    [InlineData(120, 20, "measurement.diastolic_out_of_range")]
    [InlineData(80, 80, "measurement.systolic_not_above_diastolic")]
    public async Task Handle_InvalidPressure_ReturnsTheDomainValidationErrorAndStoresNothing(int sys, int dia, string code)
    {
        var result = await Handler().HandleAsync(Command(sys: sys, dia: dia), CancellationToken.None);

        result.Error.Code.ShouldBe(code);
        result.Error.Type.ShouldBe(ErrorType.Validation);
        _days.All.ShouldBeEmpty();
        _unitOfWork.Saves.ShouldBe(0);
        _metrics.RecordedSlots.ShouldBeEmpty();
    }

    [Fact]
    public async Task Handle_InvalidPulse_IsRejected()
    {
        var result = await Handler().HandleAsync(Command(pulse: 500), CancellationToken.None);

        result.Error.ShouldBe(MeasurementErrors.PulseOutOfRange);
    }

    [Fact]
    public async Task Handle_TooLongNote_IsRejected()
    {
        var result = await Handler().HandleAsync(Command(note: new string('x', 501)), CancellationToken.None);

        result.Error.ShouldBe(MeasurementErrors.NoteTooLong);
    }

    [Fact]
    public async Task Handle_FourthReadingInASession_ReturnsConflictAndDoesNotSave()
    {
        for (var i = 0; i < 3; i++)
        {
            (await Handler().HandleAsync(Command(), CancellationToken.None)).IsSuccess.ShouldBeTrue();
        }

        var fourth = await Handler().HandleAsync(Command(), CancellationToken.None);

        fourth.Error.ShouldBe(MeasurementErrors.SessionFull);
        fourth.Error.Type.ShouldBe(ErrorType.Conflict);
        _unitOfWork.Saves.ShouldBe(3);
        _metrics.RecordedSlots.Count.ShouldBe(3);
    }

    [Fact]
    public async Task Handle_TwoUsersOnTheSameDate_GetSeparateDays()
    {
        await Handler().HandleAsync(Command(user: TestUsers.Owner), CancellationToken.None);
        await Handler().HandleAsync(Command(user: TestUsers.Stranger), CancellationToken.None);

        _days.All.Select(d => d.UserId).ShouldBe([TestUsers.Owner, TestUsers.Stranger]);
        _days.All.ShouldAllBe(d => d.Sessions.Single().Readings.Count == 1);
    }

    [Fact]
    public async Task Handle_UnknownSlot_ReturnsInvalidSlotWithoutThrowing()
    {
        var result = await Handler().HandleAsync(Command(slot: (Slot)9), CancellationToken.None);

        result.Error.ShouldBe(MeasurementErrors.InvalidSlot);
    }
}
