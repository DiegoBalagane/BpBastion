using BpBastion.Application.Abstractions;
using BpBastion.Application.Analysis;
using BpBastion.Application.Measurements;
using BpBastion.Domain.Analysis;
using BpBastion.Domain.Common;
using BpBastion.Domain.Measurements;
using BpBastion.IntegrationTests.Support;
using BpBastion.TestSupport;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace BpBastion.IntegrationTests.Persistence;

/// <summary>Repository, unit of work and schema rules against the migrated database.</summary>
[Collection(BpSuite.Name)]
public sealed class PersistenceTests(BpFixture fixture)
{
    private static readonly DateOnly Day = new(2025, 3, 10);
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.Utc;
    private readonly FakeClock _clock = new(new DateTimeOffset(2025, 3, 10, 21, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task Aggregate_SavedAndReloaded_KeepsValuesAndInsertionOrder()
    {
        var user = new UserId(Guid.NewGuid());
        var day = MeasurementDay.Create(user, Day, _clock);
        // Deliberately inserted with a later measurement time first: order is by insertion, not by time.
        Record(day, Slot.Morning, At(8, 30), 141, 91, 70, "first");
        Record(day, Slot.Morning, At(7, 0), 122, 78, null, null);
        Record(day, Slot.Evening, At(20, 0), 118, 76, 62, "evening");
        await SaveNewAsync(day);

        var loaded = await LoadAsync(user);

        loaded.UserId.ShouldBe(user);
        loaded.LocalDate.ShouldBe(Day);
        var morning = loaded.Sessions.Single(s => s.Slot == Slot.Morning).Readings;
        morning.Select(r => (r.BloodPressure.Systolic, r.BloodPressure.Diastolic, r.Pulse?.BeatsPerMinute, r.Note?.Text, r.MeasuredAtUtc))
            .ShouldBe([(141, 91, (int?)70, (string?)"first", At(8, 30)), (122, 78, null, null, At(7, 0))]);
        var evening = loaded.Sessions.Single(s => s.Slot == Slot.Evening).Readings.ShouldHaveSingleItem();
        evening.Note?.Text.ShouldBe("evening");
        evening.IsBackfilled.ShouldBeFalse();
    }

    [Fact]
    public async Task SaveChanges_WhenTheSameDayWasCreatedConcurrently_ThrowsAConcurrencyConflict()
    {
        var user = new UserId(Guid.NewGuid());
        var first = MeasurementDay.Create(user, Day, _clock);
        Record(first, Slot.Morning, At(7, 0));
        var second = MeasurementDay.Create(user, Day, _clock);
        Record(second, Slot.Evening, At(20, 0));
        await SaveNewAsync(first);

        await Should.ThrowAsync<ConcurrencyConflictException>(() => SaveNewAsync(second));

        (await ScalarForUserAsync("SELECT COUNT(*) FROM bp.MeasurementDay WHERE UserId = @User", user)).ShouldBe(1);
    }

    [Fact]
    public async Task SaveChanges_WhenOnlyReadingsChangedSinceTheDayWasLoaded_ThrowsAConcurrencyConflict()
    {
        // Two requests both see one reading in the session; without the RowVersion bump both could add and break BR-3.
        var user = new UserId(Guid.NewGuid());
        var day = MeasurementDay.Create(user, Day, _clock);
        Record(day, Slot.Morning, At(7, 0));
        await SaveNewAsync(day);

        await using var scopeA = fixture.Api.Services.CreateAsyncScope();
        await using var scopeB = fixture.Api.Services.CreateAsyncScope();
        var dayA = (await Repository(scopeA).GetByUserAndDateAsync(user, Day, CancellationToken.None))!;
        var dayB = (await Repository(scopeB).GetByUserAndDateAsync(user, Day, CancellationToken.None))!;
        Record(dayA, Slot.Morning, At(7, 1));
        Record(dayB, Slot.Morning, At(7, 2));
        await UnitOfWork(scopeA).SaveChangesAsync(CancellationToken.None);

        await Should.ThrowAsync<ConcurrencyConflictException>(() => UnitOfWork(scopeB).SaveChangesAsync(CancellationToken.None));

        (await LoadAsync(user)).Sessions.Single().Readings.Count.ShouldBe(2);
    }

    [Fact]
    public async Task CorrectAndRemove_KeepTheOldValuesInTheRevisionHistory()
    {
        var user = new UserId(Guid.NewGuid());
        var day = MeasurementDay.Create(user, Day, _clock);
        var id = Record(day, Slot.Morning, At(7, 0), 150, 95, 80, "typo");
        await SaveNewAsync(day);

        await ChangeAsync(user, loaded => loaded.CorrectReading(id, Values(130, 85, 72, "fixed")).IsSuccess.ShouldBeTrue());
        await ChangeAsync(user, loaded => loaded.RemoveReading(id).IsSuccess.ShouldBeTrue());

        var revisions = await fixture.QueryAsync<Revision>(
            "SELECT Operation, Systolic, Diastolic, Pulse, Note FROM bp.ReadingRevision WHERE UserId = @User AND ReadingId = @Id ORDER BY Id",
            new { User = user.Value, Id = id.Value });
        revisions.Select(r => (r.Operation, r.Systolic, r.Diastolic, r.Pulse, r.Note))
            .ShouldBe([("U", 150, 95, (int?)80, (string?)"typo"), ("D", 130, 85, 72, "fixed")]);
    }

    [Theory]
    [InlineData("UX_Session_DayId_Slot",
        "DECLARE @d uniqueidentifier = NEWID(); INSERT INTO bp.MeasurementDay (Id, UserId, LocalDate) VALUES (@d, @User, '2025-03-10'); INSERT INTO bp.Session (Id, DayId, Slot) VALUES (NEWID(), @d, 1), (NEWID(), @d, 1);")]
    [InlineData("UX_MeasurementDay_UserId_LocalDate",
        "INSERT INTO bp.MeasurementDay (Id, UserId, LocalDate) VALUES (NEWID(), @User, '2025-03-10'), (NEWID(), @User, '2025-03-10');")]
    [InlineData("UX_ReminderSent_UserId_LocalDate_Slot",
        "INSERT INTO bp.ReminderSent (Id, UserId, LocalDate, Slot, DueAtUtc, CreatedAtUtc) VALUES (NEWID(), @User, '2025-03-10', 1, '2025-03-10', '2025-03-10'), (NEWID(), @User, '2025-03-10', 1, '2025-03-10', '2025-03-10');")]
    public async Task UniqueIndex_RejectsASecondRow(string index, string sql)
    {
        var error = await Should.ThrowAsync<SqlException>(() => fixture.ExecuteAsync(sql, new { User = Guid.NewGuid() }));

        error.Number.ShouldBeOneOf(2601, 2627);
        error.Message.ShouldContain(index);
    }

    [Theory]
    [InlineData("CK_Reading_Systolic", 261, 80, null, 1)]
    [InlineData("CK_Reading_Diastolic", 120, 29, null, 1)]
    [InlineData("CK_Reading_SystolicAboveDiastolic", 90, 90, null, 1)]
    [InlineData("CK_Reading_Pulse", 120, 80, 221, 1)]
    [InlineData("CK_Reading_Ordinal", 120, 80, null, 0)]
    public async Task CheckConstraint_RejectsAnImplausibleRow(string constraint, int systolic, int diastolic, int? pulse, int ordinal)
    {
        var error = await Should.ThrowAsync<SqlException>(() => fixture.ExecuteAsync(
            """
            DECLARE @d uniqueidentifier = NEWID(), @s uniqueidentifier = NEWID();
            INSERT INTO bp.MeasurementDay (Id, UserId, LocalDate) VALUES (@d, @User, '2025-03-10');
            INSERT INTO bp.Session (Id, DayId, Slot) VALUES (@s, @d, 1);
            INSERT INTO bp.Reading (Id, SessionId, UserId, Systolic, Diastolic, Pulse, MeasuredAtUtc, Ordinal, IsBackfilled)
            VALUES (NEWID(), @s, @User, @Systolic, @Diastolic, @Pulse, '2025-03-10T07:00:00', @Ordinal, 0);
            """,
            new { User = Guid.NewGuid(), Systolic = systolic, Diastolic = diastolic, Pulse = pulse, Ordinal = ordinal }));

        error.Number.ShouldBe(547);
        error.Message.ShouldContain(constraint);
    }

    [Fact]
    public async Task AlertRepository_StoresTheSameFindingOnce()
    {
        // BR-13 against the real unique index.
        var user = new UserId(Guid.NewGuid());
        var anomaly = new Anomaly(
            new DetectorId("critical-threshold"),
            AnomalyType.CriticalReading,
            AnomalySeverity.Critical,
            At(7, 0),
            new DataWindow(Day, Day),
            "explanation",
            new Dictionary<string, decimal> { ["systolic"] = 190 });

        var first = await AddAlertAsync(Alert.Raise(user, anomaly, _clock));
        var second = await AddAlertAsync(Alert.Raise(user, anomaly, _clock));

        (first, second).ShouldBe((1, 0));
        (await ScalarForUserAsync("SELECT COUNT(*) FROM bp.Alert WHERE UserId = @User", user)).ShouldBe(1);
    }

    private static DateTimeOffset At(int hour, int minute) => new(Day.ToDateTime(new TimeOnly(hour, minute)), TimeSpan.Zero);

    private static ReadingValues Values(int systolic, int diastolic, int? pulse, string? note) =>
        new(
            BloodPressure.Create(systolic, diastolic).Value,
            pulse is { } beats ? Pulse.Create(beats).Value : null,
            ReadingNote.Create(note).Value);

    private ReadingId Record(MeasurementDay day, Slot slot, DateTimeOffset at, int systolic = 124, int diastolic = 79, int? pulse = 66, string? note = null)
    {
        var recorded = day.RecordReading(slot, Values(systolic, diastolic, pulse, note), at, Zone, _clock);
        recorded.IsSuccess.ShouldBeTrue();
        return recorded.Value;
    }

    private static IMeasurementDayRepository Repository(AsyncServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<IMeasurementDayRepository>();

    private static IUnitOfWork UnitOfWork(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

    private async Task SaveNewAsync(MeasurementDay day)
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        Repository(scope).Add(day);
        await UnitOfWork(scope).SaveChangesAsync(CancellationToken.None);
    }

    private async Task<MeasurementDay> LoadAsync(UserId user)
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        return (await Repository(scope).FindReadOnlyAsync(user, Day, CancellationToken.None)).ShouldNotBeNull();
    }

    private async Task ChangeAsync(UserId user, Action<MeasurementDay> change)
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var day = (await Repository(scope).GetByUserAndDateAsync(user, Day, CancellationToken.None))!;
        change(day);
        await UnitOfWork(scope).SaveChangesAsync(CancellationToken.None);
    }

    private async Task<int> AddAlertAsync(Alert alert)
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IAlertRepository>().AddNewAsync([alert], CancellationToken.None);
    }

    private Task<int> ScalarForUserAsync(string sql, UserId user) => fixture.ScalarAsync<int>(sql, new { User = user.Value });

    private sealed class Revision
    {
        public string Operation { get; set; } = string.Empty;

        public int Systolic { get; set; }

        public int Diastolic { get; set; }

        public int? Pulse { get; set; }

        public string? Note { get; set; }
    }
}
