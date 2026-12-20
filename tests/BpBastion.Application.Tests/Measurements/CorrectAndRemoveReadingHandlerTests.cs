using BpBastion.Application.Measurements;
using BpBastion.Application.Tests.Fakes;
using BpBastion.Domain.Common;
using BpBastion.Domain.Measurements;
using BpBastion.TestSupport;

namespace BpBastion.Application.Tests.Measurements;

public class CorrectAndRemoveReadingHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 10, 30, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 20);

    private readonly FakeClock _clock = new(Now);
    private readonly InMemoryMeasurementDays _days = new();
    private readonly CountingUnitOfWork _unitOfWork = new();

    private ReadingId SeedReading(UserId user, int systolic = 120)
    {
        var day = MeasurementDay.Create(user, Today, _clock);
        var values = ReadingValuesFactoryForTests(systolic);
        var id = day.RecordReading(Slot.Morning, values, Now, TimeZoneInfo.Utc, _clock).Value;
        day.ClearDomainEvents();
        _days.Add(day);
        return id;
    }

    private static ReadingValues ReadingValuesFactoryForTests(int systolic) =>
        new(BloodPressure.Create(systolic, 80).Value);

    private int StoredSystolic(UserId user) =>
        _days.All.Single(d => d.UserId == user).Sessions.Single().Readings.Single().BloodPressure.Systolic;

    // ---- Correct ----

    [Fact]
    public async Task Correct_OwnReading_ReplacesValuesAndSaves()
    {
        var id = SeedReading(TestUsers.Owner);
        var handler = new CorrectReadingHandler(_days, _unitOfWork);

        var result = await handler.HandleAsync(new CorrectReadingCommand(TestUsers.Owner, id, 150, 95, 66, "retake"), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        StoredSystolic(TestUsers.Owner).ShouldBe(150);
        _unitOfWork.Saves.ShouldBe(1);
        _days.All.Single().DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<ReadingCorrected>();
    }

    [Fact]
    public async Task Correct_AnotherUsersReading_IsNotFoundAndLeavesTheDataUntouched()
    {
        var foreignId = SeedReading(TestUsers.Stranger, systolic: 120);
        var handler = new CorrectReadingHandler(_days, _unitOfWork);

        var result = await handler.HandleAsync(new CorrectReadingCommand(TestUsers.Owner, foreignId, 200, 100, null, null), CancellationToken.None);

        result.Error.ShouldBe(MeasurementErrors.ReadingNotFound);
        result.Error.Type.ShouldBe(ErrorType.NotFound);
        StoredSystolic(TestUsers.Stranger).ShouldBe(120);
        _unitOfWork.Saves.ShouldBe(0);
    }

    [Fact]
    public async Task Correct_UnknownReading_IsNotFound()
    {
        var handler = new CorrectReadingHandler(_days, _unitOfWork);

        var result = await handler.HandleAsync(
            new CorrectReadingCommand(TestUsers.Owner, new ReadingId(Guid.NewGuid()), 120, 80, null, null), CancellationToken.None);

        result.Error.ShouldBe(MeasurementErrors.ReadingNotFound);
    }

    [Theory]
    [InlineData(80, 80)]
    [InlineData(400, 80)]
    public async Task Correct_InvalidValues_ReturnValidationErrorAndKeepTheOldReading(int sys, int dia)
    {
        var id = SeedReading(TestUsers.Owner);
        var handler = new CorrectReadingHandler(_days, _unitOfWork);

        var result = await handler.HandleAsync(new CorrectReadingCommand(TestUsers.Owner, id, sys, dia, null, null), CancellationToken.None);

        result.Error.Type.ShouldBe(ErrorType.Validation);
        StoredSystolic(TestUsers.Owner).ShouldBe(120);
        _unitOfWork.Saves.ShouldBe(0);
    }

    // ---- Remove ----

    [Fact]
    public async Task Remove_OwnReading_DeletesItAndSaves()
    {
        var id = SeedReading(TestUsers.Owner);
        var handler = new RemoveReadingHandler(_days, _unitOfWork);

        var result = await handler.HandleAsync(new RemoveReadingCommand(TestUsers.Owner, id), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        _days.All.Single().Sessions.ShouldBeEmpty();
        _unitOfWork.Saves.ShouldBe(1);
    }

    [Fact]
    public async Task Remove_AnotherUsersReading_IsNotFoundAndNothingIsDeleted()
    {
        var foreignId = SeedReading(TestUsers.Stranger);
        var handler = new RemoveReadingHandler(_days, _unitOfWork);

        var result = await handler.HandleAsync(new RemoveReadingCommand(TestUsers.Owner, foreignId), CancellationToken.None);

        result.Error.ShouldBe(MeasurementErrors.ReadingNotFound);
        _days.All.Single().Sessions.ShouldHaveSingleItem();
        _unitOfWork.Saves.ShouldBe(0);
    }

    [Fact]
    public async Task Remove_Twice_SecondCallIsNotFound()
    {
        var id = SeedReading(TestUsers.Owner);
        var handler = new RemoveReadingHandler(_days, _unitOfWork);
        await handler.HandleAsync(new RemoveReadingCommand(TestUsers.Owner, id), CancellationToken.None);

        var second = await handler.HandleAsync(new RemoveReadingCommand(TestUsers.Owner, id), CancellationToken.None);

        second.Error.ShouldBe(MeasurementErrors.ReadingNotFound);
        _unitOfWork.Saves.ShouldBe(1);
    }
}
