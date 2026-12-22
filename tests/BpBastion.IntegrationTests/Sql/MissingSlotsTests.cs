using BpBastion.Application.Privacy;
using System.Globalization;
using BpBastion.Application.Abstractions;
using BpBastion.Application.Reminders;
using BpBastion.Application.Settings;
using BpBastion.Domain.Common;
using BpBastion.Domain.Measurements;
using BpBastion.Infrastructure.Persistence;
using BpBastion.Infrastructure.Reminders;
using BpBastion.IntegrationTests.Support;
using MassTransit;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BpBastion.IntegrationTests.Sql;

/// <summary>
/// <c>bp.usp_GetMissingSlots</c> through the production <see cref="MissingSlotQuery"/>. The port of
/// db/reference/verify_missing_slots.mjs: expectations use <see cref="TimeZoneInfo"/> for the zone arithmetic,
/// independently of SQL Server's AT TIME ZONE.
/// </summary>
[Collection(BpSuite.Name)]
public sealed class MissingSlotsTests(BpFixture fixture) : IAsyncLifetime
{
    private static readonly Spec[] Users =
    [
        new(1, "Europe/Warsaw", "07:00", "20:00", 120, HasSettings: false),
        new(2, "America/New_York", "06:30", "21:00", 60),
        new(3, "Asia/Kolkata", "08:00", "19:30", 90),
        new(4, "Europe/Warsaw", "07:00", "20:00", 120, OptOut: true),
        new(5, "Europe/Warsaw", "07:00", "20:00", 120, HasSettings: false, Session: "2026-06-10"),
        new(6, "Europe/Warsaw", "07:00", "20:00", 120, HasSettings: false, Reminder: "2026-06-10"),
        new(7, "Europe/Warsaw", "07:00", "20:00", 120, HasSettings: false, CreatedAt: "2026-06-10T06:00:00"),
        new(8, "Etc/Unmapped", "07:00", "20:00", 120),
        new(9, "Europe/Warsaw", "07:00", "20:00", 600),
        new(10, "Europe/Warsaw", "07:00", "20:00", 120, HasSettings: false, NoConsent: true),
    ];

    public async Task InitializeAsync()
    {
        foreach (var user in Users)
        {
            await fixture.ExecuteAsync(
                """
                DELETE FROM bp.ReminderSent WHERE UserId = @Id;
                IF NOT EXISTS (SELECT 1 FROM auth.[User] WHERE Id = @Id)
                INSERT INTO auth.[User] (Id, DisplayName, CreatedAtUtc, EmailConfirmed, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnabled, AccessFailedCount)
                VALUES (@Id, 'Slots', @CreatedAt, 1, 0, 0, 0, 0);
                IF @HasSettings = 1 AND NOT EXISTS (SELECT 1 FROM bp.UserSettings WHERE UserId = @Id)
                INSERT INTO bp.UserSettings (UserId, TimeZoneId, MorningSlotTime, EveningSlotTime, GraceMinutes, ReminderOptOut)
                VALUES (@Id, @Zone, @Morning, @Evening, @Grace, @OptOut);
                DELETE FROM auth.HealthDataConsent WHERE UserId = @Id;
                IF @Consented = 1
                INSERT INTO auth.HealthDataConsent (Id, UserId, Version, GrantedAtUtc)
                VALUES (NEWID(), @Id, @ConsentVersion, @CreatedAt);
                """,
                new
                {
                    user.Id, CreatedAt = user.Created, user.HasSettings, user.Zone, user.Morning, user.Evening, user.Grace, user.OptOut,
                    Consented = !user.NoConsent, ConsentVersion = HealthDataConsentPolicy.CurrentVersion,
                });

            if (user.Session is { } day && await fixture.ScalarAsync<int>("SELECT COUNT(*) FROM bp.MeasurementDay WHERE UserId = @Id", new { user.Id }) == 0)
            {
                await fixture.ExecuteAsync(
                    """
                    DECLARE @DayId uniqueidentifier = NEWID(), @SessionId uniqueidentifier = NEWID();
                    INSERT INTO bp.MeasurementDay (Id, UserId, LocalDate) VALUES (@DayId, @Id, @Day);
                    INSERT INTO bp.Session (Id, DayId, Slot) VALUES (@SessionId, @DayId, 1);
                    INSERT INTO bp.Reading (Id, SessionId, UserId, Systolic, Diastolic, MeasuredAtUtc, Ordinal, IsBackfilled)
                    VALUES (NEWID(), @SessionId, @Id, 120, 80, @Day, 1, 0);
                    """,
                    new { user.Id, Day = day });
            }

            if (user.Reminder is { } reminded)
            {
                await fixture.ExecuteAsync(
                    "INSERT INTO bp.ReminderSent (Id, UserId, LocalDate, Slot, DueAtUtc, CreatedAtUtc) VALUES (NEWID(), @Id, @Day, 1, @Day, @Day)",
                    new { user.Id, Day = reminded });
            }
        }

        foreach (var (iana, windows) in new[]
        {
            ("Europe/Warsaw", "Central European Standard Time"),
            ("America/New_York", "Eastern Standard Time"),
            ("Asia/Kolkata", "India Standard Time"),
        })
        {
            await fixture.ExecuteAsync(
                "IF NOT EXISTS (SELECT 1 FROM bp.TimeZoneMap WHERE IanaId = @iana) INSERT INTO bp.TimeZoneMap (IanaId, WindowsId) VALUES (@iana, @windows)",
                new { iana, windows });
        }
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Theory]
    [InlineData("2026-06-10T06:00:00")] // morning not due, yesterday evening still inside the window
    [InlineData("2026-06-10T07:30:00")]
    [InlineData("2026-06-10T07:00:00")] // exactly at the deadline: not yet
    [InlineData("2026-06-10T07:00:01")]
    [InlineData("2026-03-29T07:00:30")] // spring forward: deadline is 09:00 CEST (+2)
    [InlineData("2026-03-29T07:00:00")]
    [InlineData("2026-10-25T08:30:00")] // fall back: deadline is 09:00 CET (+1)
    [InlineData("2026-10-25T07:30:00")]
    [InlineData("2026-06-10T22:00:00")] // stale morning dropped, evening kept
    [InlineData("2026-06-11T05:00:00")] // grace runs past midnight
    [InlineData("2026-06-12T12:00:00")]
    public async Task FindAsync_AtAnInstant_ReturnsExactlyTheOverdueSlots_OldestDeadlineFirst(string asOf)
    {
        var asOfUtc = Utc(asOf);

        var found = await FindAsync(asOfUtc);

        found.Select(Describe).Order(StringComparer.Ordinal).ShouldBe(Expected(asOfUtc));
        found.Select(f => f.DeadlineUtc).ShouldBe(found.Select(f => f.DeadlineUtc).Order());
    }

    // Hand-computed DST pins, so that a mistake shared by the oracle above cannot hide.
    [Theory]
    [InlineData("2026-03-29T07:00:30", "2026-03-29T07:00:00")] // 09:00 CEST
    [InlineData("2026-10-25T08:30:00", "2026-10-25T08:00:00")] // 09:00 CET
    public async Task FindAsync_OnDstChangeDays_PutsTheMorningDeadlineAtTheLocalWallClockTime(string asOf, string deadline)
    {
        var found = await FindAsync(Utc(asOf));

        var morning = found.Single(f => f.UserId.Value == Users[0].Id && f.Slot == Slot.Morning);
        morning.DeadlineUtc.ShouldBe(Utc(deadline));
    }

    [Fact]
    public async Task Dispatcher_AfterEnqueuing_TheSameSlotsAreNotReturnedAgain()
    {
        var asOf = Utc("2026-07-15T07:30:00");
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BpDbContext>();
        var slot = (await FindAsync(asOf)).Single(f => f.UserId.Value == Users[0].Id && f.Slot == Slot.Morning);

        var sent = await new ReminderDispatcher(db, scope.ServiceProvider.GetRequiredService<IPublishEndpoint>())
            .EnqueueAsync([slot], asOf, CancellationToken.None);

        sent.ShouldBe(1);
        (await FindAsync(asOf)).ShouldNotContain(f => f.UserId.Value == Users[0].Id && f.Slot == Slot.Morning);
        var outbox = await db.Database
            .SqlQuery<int>($"SELECT COUNT(*) AS Value FROM bp.OutboxMessage WHERE Body LIKE {"%" + Users[0].Id.ToString("D") + "%"} AND Body LIKE '%2026-07-15%'")
            .SingleAsync();
        outbox.ShouldBe(1);
    }

    [Theory]
    [InlineData("NULL", 720, 1, 50020)]
    [InlineData("'2026-06-10'", 0, 1, 50021)]
    [InlineData("'2026-06-10'", 2881, 1, 50021)]
    [InlineData("'2026-06-10'", 720, 0, 50022)]
    public async Task Procedure_InvalidArguments_Throw(string asOf, int maxOverdue, int maxRows, int error)
    {
        var exception = await Should.ThrowAsync<SqlException>(() => fixture.ExecuteAsync(
            $"EXEC bp.usp_GetMissingSlots @AsOfUtc = {asOf}, @MaxOverdueMinutes = {maxOverdue}, @MaxRows = {maxRows}, @ConsentVersion = '{HealthDataConsentPolicy.CurrentVersion}'"));

        exception.Number.ShouldBe(error);
    }

    [Fact]
    public async Task EnsureMappedAsync_MapsZonesInUse_AndReportsAnUnknownOneOnce()
    {
        var user = Guid.NewGuid();
        await fixture.ExecuteAsync(
            """
            DELETE FROM bp.TimeZoneMap WHERE IanaId = 'Asia/Tokyo';
            INSERT INTO bp.UserSettings (UserId, TimeZoneId, MorningSlotTime, EveningSlotTime, GraceMinutes, ReminderOptOut)
            VALUES (@user, 'Asia/Tokyo', '07:00', '20:00', 120, 0);
            """,
            new { user });
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var catalog = new TimeZoneCatalog(scope.ServiceProvider.GetRequiredService<BpDbContext>(), new UnmappedZoneMemory());

        var first = await catalog.EnsureMappedAsync("Europe/Warsaw", CancellationToken.None);
        var second = await catalog.EnsureMappedAsync("Europe/Warsaw", CancellationToken.None);

        first.ShouldBe(["Etc/Unmapped"]);
        second.ShouldBeEmpty();
        (await fixture.ScalarAsync<string>("SELECT WindowsId FROM bp.TimeZoneMap WHERE IanaId = 'Asia/Tokyo'"))
            .ShouldBe("Tokyo Standard Time");
    }

    private async Task<List<MissingSlot>> FindAsync(DateTimeOffset asOfUtc)
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var query = new MissingSlotQuery(
            scope.ServiceProvider.GetRequiredService<BpDbContext>(),
            scope.ServiceProvider.GetRequiredService<IBpMetrics>(),
            TimeProvider.System);
        var found = await query.FindAsync(
            asOfUtc, EffectiveUserSettings.Default, new ReminderOptions { BatchSize = 10_000 }, CancellationToken.None);
        var mine = Users.Select(u => u.Id).ToHashSet();
        return found.Where(f => mine.Contains(f.UserId.Value)).ToList();
    }

    private static List<string> Expected(DateTimeOffset asOfUtc)
    {
        var rows = new List<string>();
        foreach (var user in Users.Where(u => !u.OptOut && !u.NoConsent && u.Zone != "Etc/Unmapped"))
        {
            var zone = TimeZoneInfo.FindSystemTimeZoneById(user.Zone);
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(asOfUtc, zone).DateTime);
            for (var back = -1; back <= 4; back++) // wider than the procedure's three candidate days, on purpose
            {
                var date = today.AddDays(-back);
                var text = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                foreach (var (slot, time) in new[] { (Slot.Morning, user.Morning), (Slot.Evening, user.Evening) })
                {
                    var local = date.ToDateTime(TimeOnly.Parse(time, CultureInfo.InvariantCulture));
                    var start = TimeZoneInfo.ConvertTimeToUtc(local, zone);
                    var deadline = TimeZoneInfo.ConvertTimeToUtc(local.AddMinutes(user.Grace), zone);
                    var due = deadline < asOfUtc.UtcDateTime && asOfUtc.UtcDateTime <= deadline.AddHours(12);
                    var measured = slot == Slot.Morning && user.Session == text;
                    var reminded = slot == Slot.Morning && user.Reminder == text;
                    if (due && user.Created <= start && !measured && !reminded)
                    {
                        rows.Add(string.Create(CultureInfo.InvariantCulture, $"{user.Id}|{text}|{slot}|{deadline:s}"));
                    }
                }
            }
        }

        rows.Sort(StringComparer.Ordinal);
        return rows;
    }

    private static string Describe(MissingSlot f) => string.Create(
        CultureInfo.InvariantCulture, $"{f.UserId.Value}|{f.LocalDate:yyyy-MM-dd}|{f.Slot}|{f.DeadlineUtc.UtcDateTime:s}");

    private static DateTimeOffset Utc(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);

    private sealed record Spec(
        int Number,
        string Zone,
        string Morning,
        string Evening,
        int Grace,
        bool HasSettings = true,
        bool OptOut = false,
        string? Session = null,
        string? Reminder = null,
        string CreatedAt = "2026-01-01T00:00:00",
        bool NoConsent = false)
    {
        public Guid Id { get; } = new($"f1f1f1f1-0000-4000-8000-{800 + Number:D12}");

        public DateTime Created => DateTime.Parse(CreatedAt, CultureInfo.InvariantCulture);
    }
}
