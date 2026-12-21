using System.Globalization;
using BpBastion.Application.Abstractions;
using BpBastion.Application.Reports;
using BpBastion.Domain.Analysis;
using BpBastion.Domain.Common;
using BpBastion.Infrastructure.Persistence.Reads;
using BpBastion.Infrastructure.Reports;
using BpBastion.IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace BpBastion.IntegrationTests.Sql;

/// <summary>
/// <c>bp.usp_GetDoctorReportData</c> read through the production <see cref="ReportDataReader"/> on the reference
/// dataset. Expectations are plain C# arithmetic over the raw rows of the base tables (the port of
/// db/reference/verify_report.mjs), never over the objects under test.
/// </summary>
[Collection(BpSuite.Name)]
public sealed class DoctorReportDataTests(BpFixture fixture) : IAsyncLifetime
{
    private const decimal Tolerance = 0.0001m;
    private static readonly Guid UserA = new("f1f1f1f1-0000-4000-8000-00000000000a");
    private static readonly Guid UserB = new("f1f1f1f1-0000-4000-8000-00000000000b");

    public async Task InitializeAsync()
    {
        await fixture.ReferenceDataAsync();

        // The reader also loads the display name, so the two fixture users need account rows.
        foreach (var user in new[] { UserA, UserB })
        {
            await fixture.ExecuteAsync(
                """
                IF NOT EXISTS (SELECT 1 FROM auth.[User] WHERE Id = @Id)
                INSERT INTO auth.[User] (Id, DisplayName, CreatedAtUtc, EmailConfirmed, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnabled, AccessFailedCount)
                VALUES (@Id, 'Reference', '2026-01-01', 1, 0, 0, 0, 0)
                """,
                new { Id = user });
        }
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Theory]
    [InlineData("a", "2026-11-02", "2026-11-13")] // full range, variability shown
    [InlineData("a", "2026-11-02", "2026-11-04")] // short range: preliminary, variability withheld
    [InlineData("a", "2026-11-05", "2026-11-05")] // no data at all
    [InlineData("b", "2026-11-02", "2026-11-13")] // the other user sees only their own rows
    [InlineData("a", "2026-11-02", "2026-11-09")]
    public async Task Procedure_SummaryDaysClassesAndVariability_MatchArithmeticOverRawRows(string who, string from, string to)
    {
        var user = who == "a" ? UserA : UserB;
        var (rangeStart, rangeEnd) = (DateOnly.Parse(from, CultureInfo.InvariantCulture), DateOnly.Parse(to, CultureInfo.InvariantCulture));
        var rows = await RawRowsAsync(user, rangeStart, rangeEnd);

        var report = await ReadAsync(user, rangeStart, rangeEnd);

        var days = rows.Select(r => r.LocalDate).Distinct().Order().ToList();
        var included = rows.Where(r => days.Count > 0 && r.LocalDate != days[0]).ToList();
        var summary = report.Summary;
        summary.DaysInRange.ShouldBe(rangeEnd.DayNumber - rangeStart.DayNumber + 1);
        summary.DaysWithData.ShouldBe(days.Count);
        summary.SessionCount.ShouldBe(rows.Select(r => (r.LocalDate, r.Slot)).Distinct().Count());
        summary.ReadingCount.ShouldBe(rows.Count);
        summary.ExcludedDate.ShouldBe(days.Count == 0 ? null : DateOnly.FromDateTime(days[0]));
        summary.IncludedReadingCount.ShouldBe(included.Count);
        summary.IsPreliminary.ShouldBe(included.Count < 12);
        summary.Completeness.ShouldBe(rows.Count(r => r.Ordinal <= 2) / (4m * summary.DaysInRange), Tolerance);
        Close(summary.Systolic, Mean(included.Select(r => (decimal)r.Systolic)));
        Close(summary.Diastolic, Mean(included.Select(r => (decimal)r.Diastolic)));
        Close(summary.Pulse, Mean(included.Where(r => r.Pulse is not null).Select(r => (decimal)r.Pulse!.Value)));

        report.Days.Select(d => d.Date).ShouldBe(days.Select(DateOnly.FromDateTime));
        report.Days.Select(d => d.IsExcluded).ShouldBe(days.Select((_, i) => i == 0));
        var daily = new List<(decimal Systolic, decimal Diastolic)>();
        foreach (var day in report.Days)
        {
            var mine = rows.Where(r => DateOnly.FromDateTime(r.LocalDate) == day.Date).ToList();
            var systolic = mine.Average(r => (decimal)r.Systolic);
            var diastolic = mine.Average(r => (decimal)r.Diastolic);
            daily.Add((systolic, diastolic));
            day.ReadingCount.ShouldBe(mine.Count);
            Close(day.Systolic, systolic);
            Close(day.Diastolic, diastolic);
            Close(day.MorningSystolic, Mean(mine.Where(r => r.Slot == 1).Select(r => (decimal)r.Systolic)));
            Close(day.EveningSystolic, Mean(mine.Where(r => r.Slot == 2).Select(r => (decimal)r.Systolic)));
            day.Classification.ShouldBe(Classify(systolic, diastolic));
        }

        var classes = daily.Select(d => Classify(d.Systolic, d.Diastolic)).ToList();
        report.Classes.ShouldBe(new ReportClassCounts(
            classes.Count(c => c == ReadingClassification.Normal),
            classes.Count(c => c == ReadingClassification.Borderline),
            classes.Count(c => c == ReadingClassification.Elevated)));

        report.Variability.DayCount.ShouldBe(days.Count);
        report.Variability.IsSufficient.ShouldBe(days.Count >= 6);
        if (days.Count >= 6)
        {
            var values = daily.Select(d => (double)d.Systolic).ToList();
            var mean = values.Average();
            var sd = Math.Sqrt(values.Sum(v => (v - mean) * (v - mean)) / (values.Count - 1));
            var arv = values.Skip(1).Select((v, i) => Math.Abs(v - values[i])).Average();
            Close(report.Variability.Systolic!.Sd, (decimal)sd);
            Close(report.Variability.Systolic.Cv, (decimal)(sd / mean * 100));
            Close(report.Variability.Systolic.Arv, (decimal)arv);
        }
        else
        {
            report.Variability.Systolic.ShouldBeNull();
            report.Variability.Diastolic.ShouldBeNull();
        }
    }

    [Fact]
    public async Task Procedure_Alerts_AreThoseOverlappingTheRange_NotSupersededNorOthers()
    {
        var report = await ReadAsync(UserA, new DateOnly(2026, 11, 2), new DateOnly(2026, 11, 13));

        // A3 is superseded, A6 lies after the range, B1 belongs to the other user; order is by occurrence.
        report.Alerts.Select(a => a.Explanation).ShouldBe(
        [
            "Alert A4 overlaps the range start",
            "Alert A1 critical",
            "Alert A2 streak acknowledged",
            "Alert A5 overlaps the range end",
        ]);
    }

    [Fact]
    public async Task Procedure_InvertedRange_Throws()
    {
        var error = await Should.ThrowAsync<SqlException>(() => fixture.ExecuteAsync(
            "EXEC bp.usp_GetDoctorReportData @UserId = @User, @From = '2026-11-13', @To = '2026-11-02'",
            new { User = UserA }));

        error.Number.ShouldBe(50010);
    }

    private async Task<DoctorReportData> ReadAsync(Guid user, DateOnly rangeStart, DateOnly rangeEnd)
    {
        await using var connections = new ReadConnectionFactory(
            fixture.ConnectionString, fixture.Api.Services.GetRequiredService<IBpMetrics>(), TimeProvider.System);
        var report = await new ReportDataReader(connections).ReadAsync(new UserId(user), rangeStart, rangeEnd, CancellationToken.None);
        return report.ShouldNotBeNull();
    }

    private Task<List<RawRow>> RawRowsAsync(Guid user, DateOnly rangeStart, DateOnly rangeEnd) => fixture.QueryAsync<RawRow>(
        """
        SELECT d.LocalDate, s.Slot, r.Ordinal, r.Systolic, r.Diastolic, r.Pulse
        FROM bp.MeasurementDay AS d JOIN bp.Session AS s ON s.DayId = d.Id JOIN bp.Reading AS r ON r.SessionId = s.Id
        WHERE d.UserId = @User AND d.LocalDate >= @From AND d.LocalDate <= @To
        """,
        new { User = user, From = rangeStart.ToDateTime(TimeOnly.MinValue), To = rangeEnd.ToDateTime(TimeOnly.MinValue) });

    private static decimal? Mean(IEnumerable<decimal> values)
    {
        var list = values.ToList();
        return list.Count == 0 ? null : list.Average();
    }

    private static void Close(decimal? actual, decimal? expected)
    {
        if (expected is null)
        {
            actual.ShouldBeNull();
        }
        else
        {
            actual.ShouldNotBeNull().ShouldBe(expected.Value, Tolerance);
        }
    }

    // BR-5 with the default thresholds.
    private static ReadingClassification Classify(decimal systolic, decimal diastolic) =>
        systolic >= 135 || diastolic >= 85 ? ReadingClassification.Elevated
        : systolic < 130 && diastolic < 80 ? ReadingClassification.Normal
        : ReadingClassification.Borderline;

    private sealed class RawRow
    {
        public DateTime LocalDate { get; set; }

        public byte Slot { get; set; }

        public int Ordinal { get; set; }

        public int Systolic { get; set; }

        public int Diastolic { get; set; }

        public int? Pulse { get; set; }
    }
}
