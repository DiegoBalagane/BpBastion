using BpBastion.Application.Measurements;
using BpBastion.Application.Settings;
using BpBastion.Application.Tests.Fakes;
using BpBastion.Domain.Measurements;
using BpBastion.TestSupport;

namespace BpBastion.Application.Tests.Measurements;

public class GetDayHandlerTests
{
    private static readonly DateOnly Day = new(2026, 12, 20);

    private readonly InMemoryMeasurementDays _days = new();

    // Default slots 07:00 and 20:00 with a 2 h grace: overdue strictly after 09:00 and 22:00 Warsaw time (UTC+1).
    private GetDayHandler Handler(DateTimeOffset nowUtc) =>
        new(_days, new StubSettingsReader(), new FakeClock(nowUtc));

    private static DateTimeOffset WarsawTime(int day, int hour, int minute, int second = 0) =>
        new DateTimeOffset(2026, 12, day, hour, minute, second, TimeSpan.Zero).AddHours(-1);

    private async Task<DayView> Get(DateTimeOffset now, DateOnly? date = null) =>
        (await Handler(now).HandleAsync(new GetDayQuery(TestUsers.Owner, date ?? Day), CancellationToken.None)).Value;

    [Theory]
    [InlineData(6, 59, 59, SlotStatus.Missing)]
    [InlineData(9, 0, 0, SlotStatus.Missing)] // exactly slot + grace is still on time (BR-12 "after")
    [InlineData(9, 0, 1, SlotStatus.Overdue)]
    public async Task Morning_WithoutSession_ChangesToOverdueOnlyAfterSlotPlusGrace(int hour, int minute, int second, SlotStatus expected)
    {
        var view = await Get(WarsawTime(20, hour, minute, second));

        view.Slots.Single(s => s.Slot == Slot.Morning).Status.ShouldBe(expected);
    }

    [Fact]
    public async Task Evening_IsIndependentFromMorning()
    {
        var view = await Get(WarsawTime(20, 12, 0));

        view.Slots.Single(s => s.Slot == Slot.Morning).Status.ShouldBe(SlotStatus.Overdue);
        view.Slots.Single(s => s.Slot == Slot.Evening).Status.ShouldBe(SlotStatus.Missing);
    }

    [Fact]
    public async Task PastDayWithoutData_IsOverdueForBothSlots()
    {
        var view = await Get(WarsawTime(20, 8, 0), new DateOnly(2026, 12, 18));

        view.Slots.ShouldAllBe(s => s.Status == SlotStatus.Overdue);
    }

    [Fact]
    public async Task FutureDay_IsMissingForBothSlots()
    {
        var view = await Get(WarsawTime(20, 23, 0), new DateOnly(2026, 12, 21));

        view.Slots.ShouldAllBe(s => s.Status == SlotStatus.Missing);
    }

    [Fact]
    public async Task SlotWithASession_IsDoneEvenWhenTheDeadlinePassed_AndExposesItsAverageAndReadings()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 20, 6, 0, 0, TimeSpan.Zero));
        var day = MeasurementDay.Create(TestUsers.Owner, Day, clock);
        day.RecordReading(
            Slot.Morning,
            new ReadingValues(BloodPressure.Create(120, 80).Value, Pulse.Create(60).Value, ReadingNote.Create("n").Value),
            clock.GetUtcNow(),
            TimeZoneInfo.Utc,
            clock);
        day.RecordReading(Slot.Morning, new ReadingValues(BloodPressure.Create(130, 90).Value), clock.GetUtcNow(), TimeZoneInfo.Utc, clock);
        _days.Add(day);

        var view = await Get(WarsawTime(20, 15, 0));

        var morning = view.Slots.Single(s => s.Slot == Slot.Morning);
        morning.Status.ShouldBe(SlotStatus.Done);
        morning.Average.ShouldNotBeNull().Systolic.ShouldBe(125m);
        morning.Average.PulsePressure.ShouldBe(40m);
        morning.Readings.Count.ShouldBe(2);
        morning.Readings[0].Pulse.ShouldBe(60);
        morning.Readings[0].Note.ShouldBe("n");
        view.Slots.Single(s => s.Slot == Slot.Evening).Average.ShouldBeNull();
    }

    [Fact]
    public async Task SlotViews_CarryTheConfiguredTimesAndTheOverdueInstant()
    {
        var view = await Get(WarsawTime(20, 0, 0));

        var morning = view.Slots.Single(s => s.Slot == Slot.Morning);
        morning.SlotTime.ShouldBe(new TimeOnly(7, 0));
        morning.OverdueAfter.ShouldBe(new TimeOnly(9, 0));
        view.TimeZone.ShouldBe("Europe/Warsaw");
        view.Date.ShouldBe(Day);
    }

    [Fact]
    public async Task AnotherUsersData_IsNeverShown()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 20, 6, 0, 0, TimeSpan.Zero));
        var strangers = MeasurementDay.Create(TestUsers.Stranger, Day, clock);
        strangers.RecordReading(Slot.Morning, new ReadingValues(BloodPressure.Create(120, 80).Value), clock.GetUtcNow(), TimeZoneInfo.Utc, clock);
        _days.Add(strangers);

        var view = await Get(WarsawTime(20, 8, 0));

        view.Slots.ShouldAllBe(s => s.Readings.Count == 0);
    }

    [Fact]
    public async Task DateOutsideTheSupportedWindow_IsRejected()
    {
        var result = await Handler(WarsawTime(20, 8, 0)).HandleAsync(
            new GetDayQuery(TestUsers.Owner, new DateOnly(1999, 1, 1)), CancellationToken.None);

        result.Error.ShouldBe(MeasurementRequestErrors.DateOutOfRange);
    }

    [Fact]
    public async Task CustomSettings_ChangeSlotTimesAndGrace()
    {
        var settings = new EffectiveUserSettings("UTC", new TimeOnly(6, 0), new TimeOnly(21, 0), TimeSpan.FromMinutes(30));
        var handler = new GetDayHandler(_days, new StubSettingsReader(settings), new FakeClock(new DateTimeOffset(2026, 12, 20, 6, 31, 0, TimeSpan.Zero)));

        var view = (await handler.HandleAsync(new GetDayQuery(TestUsers.Owner, Day), CancellationToken.None)).Value;

        view.Slots.Single(s => s.Slot == Slot.Morning).Status.ShouldBe(SlotStatus.Overdue);
        view.Slots.Single(s => s.Slot == Slot.Morning).OverdueAfter.ShouldBe(new TimeOnly(6, 30));
    }
}
