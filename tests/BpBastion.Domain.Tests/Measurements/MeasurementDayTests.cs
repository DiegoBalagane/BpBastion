using BpBastion.Domain.Common;
using BpBastion.Domain.Measurements;
using BpBastion.TestSupport;

namespace BpBastion.Domain.Tests.Measurements;

public class MeasurementDayTests
{
    // 12:00 UTC = 14:00 in the UTC+2 test zone, on 2026-12-20.
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 20);

    private readonly FakeClock _clock = new(Now);

    private MeasurementDay NewDay(DateOnly? date = null) =>
        MeasurementDay.Create(TestData.User, date ?? Today, _clock);

    private Result<ReadingId> Record(MeasurementDay day, Slot slot, int sys = 120, int dia = 80, DateTimeOffset? at = null) =>
        day.RecordReading(slot, TestData.Values(sys, dia), at ?? Now, TestData.Plus2, _clock);

    // ---- Create ----

    [Fact]
    public void Create_EmptyUserId_Throws()
    {
        Should.Throw<ArgumentException>(() => MeasurementDay.Create(new UserId(Guid.Empty), Today, _clock));
    }

    [Fact]
    public void Create_StartsEmptyWithoutAverageOrEvents()
    {
        var day = NewDay();

        day.UserId.ShouldBe(TestData.User);
        day.LocalDate.ShouldBe(Today);
        day.Sessions.ShouldBeEmpty();
        day.Average.ShouldBeNull();
        day.DomainEvents.ShouldBeEmpty();
    }

    // ---- BR-3: one session per slot, at most 3 readings ----

    [Fact]
    public void RecordReading_FirstReading_StartsSessionForSlot()
    {
        var day = NewDay();

        var result = Record(day, Slot.Morning);

        result.IsSuccess.ShouldBeTrue();
        var session = day.Sessions.ShouldHaveSingleItem();
        session.Slot.ShouldBe(Slot.Morning);
        session.Readings.ShouldHaveSingleItem().Id.ShouldBe(result.Value);
    }

    [Fact]
    public void RecordReading_SameSlotTwice_ReusesTheSession()
    {
        var day = NewDay();

        Record(day, Slot.Morning).IsSuccess.ShouldBeTrue();
        Record(day, Slot.Morning).IsSuccess.ShouldBeTrue();

        day.Sessions.ShouldHaveSingleItem().Readings.Count.ShouldBe(2);
    }

    [Fact]
    public void RecordReading_DifferentSlots_CreateSeparateSessions()
    {
        var day = NewDay();

        Record(day, Slot.Morning);
        Record(day, Slot.Evening);

        day.Sessions.Select(s => s.Slot).ShouldBe([Slot.Morning, Slot.Evening]);
    }

    [Fact]
    public void RecordReading_ThirdReadingIsAccepted_FourthIsRejectedWithoutChange()
    {
        var day = NewDay();
        for (var i = 0; i < MeasurementSession.MaxReadings; i++)
        {
            Record(day, Slot.Morning).IsSuccess.ShouldBeTrue();
        }

        var eventsBefore = day.DomainEvents.Count;
        var fourth = Record(day, Slot.Morning);

        fourth.IsFailure.ShouldBeTrue();
        fourth.Error.ShouldBe(MeasurementErrors.SessionFull);
        day.Sessions.ShouldHaveSingleItem().Readings.Count.ShouldBe(3);
        day.DomainEvents.Count.ShouldBe(eventsBefore);
    }

    [Fact]
    public void RecordReading_FullMorningSession_DoesNotBlockTheEveningSlot()
    {
        var day = NewDay();
        for (var i = 0; i < MeasurementSession.MaxReadings; i++)
        {
            Record(day, Slot.Morning);
        }

        Record(day, Slot.Evening).IsSuccess.ShouldBeTrue();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(-1)]
    public void RecordReading_UnknownSlot_ReturnsInvalidSlot(int rawSlot)
    {
        var day = NewDay();

        var result = Record(day, (Slot)rawSlot);

        result.Error.ShouldBe(MeasurementErrors.InvalidSlot);
        day.Sessions.ShouldBeEmpty();
    }

    // ---- BR-4: future readings, clock skew tolerance, backfill ----

    [Fact]
    public void RecordReading_ExactlyAtSkewTolerance_IsAccepted()
    {
        var day = NewDay();

        Record(day, Slot.Morning, at: Now + MeasurementDay.ClockSkewTolerance).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public void RecordReading_OneSecondBeyondSkewTolerance_IsRejectedAsFuture()
    {
        var day = NewDay();

        var result = Record(day, Slot.Morning, at: Now + MeasurementDay.ClockSkewTolerance + TimeSpan.FromSeconds(1));

        result.Error.ShouldBe(MeasurementErrors.ReadingInFuture);
        day.Sessions.ShouldBeEmpty();
        day.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public void ClockSkewTolerance_IsFiveMinutes()
    {
        MeasurementDay.ClockSkewTolerance.ShouldBe(TimeSpan.FromMinutes(5));
    }

    [Fact]
    public void RecordReading_FutureInstantGivenInAnotherOffset_IsComparedInUtc()
    {
        var day = NewDay();
        // 12:10 UTC written as 15:10+03:00 is still 10 minutes ahead of the 12:00 UTC clock.
        var at = new DateTimeOffset(2026, 12, 20, 15, 10, 0, TimeSpan.FromHours(3));

        Record(day, Slot.Morning, at: at).Error.ShouldBe(MeasurementErrors.ReadingInFuture);
    }

    [Fact]
    public void RecordReading_EarlierToday_IsNotBackfilled()
    {
        var day = NewDay();

        Record(day, Slot.Morning, at: Now - TimeSpan.FromHours(3));

        day.Sessions[0].Readings[0].IsBackfilled.ShouldBeFalse();
    }

    [Fact]
    public void RecordReading_ForAPastLocalDay_IsMarkedBackfilled()
    {
        var yesterday = Today.AddDays(-1);
        var day = NewDay(yesterday);
        var at = new DateTimeOffset(2026, 12, 19, 5, 0, 0, TimeSpan.Zero); // 07:00 local on 2026-12-19

        var result = Record(day, Slot.Morning, at: at);

        result.IsSuccess.ShouldBeTrue();
        day.Sessions[0].Readings[0].IsBackfilled.ShouldBeTrue();
        day.DomainEvents.OfType<ReadingRecorded>().Single().IsBackfilled.ShouldBeTrue();
    }

    [Fact]
    public void RecordReading_TimestampOnAnotherLocalDay_IsRejected()
    {
        var day = NewDay(Today.AddDays(-1));

        // "now" is 2026-12-20 locally, but the aggregate is 2026-12-19.
        Record(day, Slot.Morning, at: Now).Error.ShouldBe(MeasurementErrors.ReadingOutsideDay);
    }

    [Theory]
    [InlineData(21, 59, true)] // 23:59 local on 2026-12-19 (UTC 21:59) belongs to the 19th
    [InlineData(22, 0, false)] // 00:00 local on 2026-12-20 (UTC 22:00 on the 19th) does not
    public void RecordReading_DayBoundaryUsesTheUserTimeZone_NotUtc(int utcHour, int utcMinute, bool belongsTo19th)
    {
        var day = NewDay(new DateOnly(2026, 12, 19));
        var at = new DateTimeOffset(2026, 12, 19, utcHour, utcMinute, 0, TimeSpan.Zero);

        Record(day, Slot.Evening, at: at).IsSuccess.ShouldBe(belongsTo19th);
    }

    // ---- Events ----

    [Fact]
    public void RecordReading_RaisesReadingRecordedWithSessionAverage()
    {
        var day = NewDay();
        Record(day, Slot.Morning, sys: 120, dia: 80);

        var second = Record(day, Slot.Morning, sys: 140, dia: 90);

        var evt = day.DomainEvents.OfType<ReadingRecorded>().Last();
        evt.ReadingId.ShouldBe(second.Value);
        evt.UserId.ShouldBe(TestData.User);
        evt.DayId.ShouldBe(day.Id);
        evt.LocalDate.ShouldBe(Today);
        evt.Slot.ShouldBe(Slot.Morning);
        evt.MeasuredAtUtc.ShouldBe(Now);
        evt.SessionAverage.Systolic.ShouldBe(130m);
        evt.SessionAverage.Diastolic.ShouldBe(85m);
    }

    [Fact]
    public void ClearDomainEvents_EmptiesTheList()
    {
        var day = NewDay();
        Record(day, Slot.Morning);

        day.ClearDomainEvents();

        day.DomainEvents.ShouldBeEmpty();
    }

    // ---- Day average ----

    [Fact]
    public void Average_IsMeanOfAllReadingsAcrossSessions_NotMeanOfSessionMeans()
    {
        var day = NewDay();
        Record(day, Slot.Morning, sys: 120, dia: 80);
        Record(day, Slot.Morning, sys: 120, dia: 80);
        Record(day, Slot.Evening, sys: 150, dia: 90); // 1 reading vs 2: the weights differ

        var average = day.Average.ShouldNotBeNull();

        average.Systolic.ShouldBe(390m / 3m); // 130, not (120 + 150) / 2 = 135
        average.ReadingCount.ShouldBe(3);
    }

    // ---- CorrectReading (BR-14) ----

    [Fact]
    public void CorrectReading_ReplacesValuesKeepsIdAndTimestamp_RaisesCorrected()
    {
        var day = NewDay();
        var id = Record(day, Slot.Morning, sys: 120, dia: 80).Value;
        day.ClearDomainEvents();

        var result = day.CorrectReading(id, TestData.Values(190, 100, pulse: 70, note: "typo"));

        result.IsSuccess.ShouldBeTrue();
        var reading = day.Sessions[0].Readings.Single();
        reading.Id.ShouldBe(id);
        reading.MeasuredAtUtc.ShouldBe(Now);
        reading.BloodPressure.Systolic.ShouldBe(190);
        reading.Pulse!.BeatsPerMinute.ShouldBe(70);
        reading.Note!.Text.ShouldBe("typo");
        var evt = day.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<ReadingCorrected>();
        evt.ReadingId.ShouldBe(id);
        evt.SessionAverage.Systolic.ShouldBe(190m);
    }

    [Fact]
    public void CorrectReading_UpdatesSessionAverageAmongSeveralReadings()
    {
        var day = NewDay();
        var first = Record(day, Slot.Morning, sys: 120, dia: 80).Value;
        Record(day, Slot.Morning, sys: 130, dia: 80);

        day.CorrectReading(first, TestData.Values(100, 70));

        day.Sessions[0].Average.Systolic.ShouldBe(115m);
    }

    [Fact]
    public void CorrectReading_AnOmittedPulseClearsIt()
    {
        var day = NewDay();
        var id = day.RecordReading(Slot.Morning, TestData.Values(120, 80, pulse: 70), Now, TestData.Plus2, _clock).Value;

        day.CorrectReading(id, TestData.Values(120, 80));

        day.Sessions[0].Readings[0].Pulse.ShouldBeNull();
    }

    [Fact]
    public void CorrectReading_UnknownId_ReturnsNotFoundAndRaisesNothing()
    {
        var day = NewDay();
        Record(day, Slot.Morning);
        day.ClearDomainEvents();

        var result = day.CorrectReading(new ReadingId(Guid.NewGuid()), TestData.Values(130, 85));

        result.Error.ShouldBe(MeasurementErrors.ReadingNotFound);
        day.DomainEvents.ShouldBeEmpty();
        day.Sessions[0].Readings[0].BloodPressure.Systolic.ShouldBe(120);
    }

    // ---- RemoveReading (BR-14) ----

    [Fact]
    public void RemoveReading_OneOfSeveral_KeepsSessionAndReportsRemainingAverage()
    {
        var day = NewDay();
        var first = Record(day, Slot.Morning, sys: 120, dia: 80).Value;
        Record(day, Slot.Morning, sys: 140, dia: 90);
        day.ClearDomainEvents();

        var result = day.RemoveReading(first);

        result.IsSuccess.ShouldBeTrue();
        day.Sessions.ShouldHaveSingleItem().Readings.Count.ShouldBe(1);
        var evt = day.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<ReadingRemoved>();
        evt.ReadingId.ShouldBe(first);
        evt.Slot.ShouldBe(Slot.Morning);
        evt.SessionAverage.ShouldNotBeNull().Systolic.ShouldBe(140m);
    }

    [Fact]
    public void RemoveReading_LastOfSession_DropsTheSessionAndHasNoAverage()
    {
        var day = NewDay();
        var only = Record(day, Slot.Evening).Value;
        Record(day, Slot.Morning);
        day.ClearDomainEvents();

        day.RemoveReading(only);

        day.Sessions.ShouldHaveSingleItem().Slot.ShouldBe(Slot.Morning);
        day.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<ReadingRemoved>().SessionAverage.ShouldBeNull();
    }

    [Fact]
    public void RemoveReading_FreesCapacityOfAFullSession()
    {
        var day = NewDay();
        var ids = Enumerable.Range(0, 3).Select(_ => Record(day, Slot.Morning).Value).ToList();

        day.RemoveReading(ids[0]);

        Record(day, Slot.Morning).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public void RemoveReading_UnknownId_ReturnsNotFoundAndRaisesNothing()
    {
        var day = NewDay();
        Record(day, Slot.Morning);
        day.ClearDomainEvents();

        var result = day.RemoveReading(new ReadingId(Guid.NewGuid()));

        result.Error.ShouldBe(MeasurementErrors.ReadingNotFound);
        day.DomainEvents.ShouldBeEmpty();
        day.Sessions.ShouldHaveSingleItem().Readings.Count.ShouldBe(1);
    }

    [Fact]
    public void RemoveReading_SameIdTwice_SecondCallIsNotFound()
    {
        var day = NewDay();
        var id = Record(day, Slot.Morning).Value;
        Record(day, Slot.Morning);

        day.RemoveReading(id).IsSuccess.ShouldBeTrue();

        day.RemoveReading(id).Error.ShouldBe(MeasurementErrors.ReadingNotFound);
    }
}
