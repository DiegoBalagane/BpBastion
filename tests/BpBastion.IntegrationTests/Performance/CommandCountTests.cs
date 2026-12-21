using System.Net;
using System.Net.Http.Json;
using BpBastion.IntegrationTests.Support;
using Xunit.Abstractions;

namespace BpBastion.IntegrationTests.Performance;

/// <summary>N+1 guard: the number of database commands per request does not depend on how much data the user has.</summary>
[Collection(BpSuite.Name)]
public sealed class CommandCountTests(BpFixture fixture, ITestOutputHelper output)
{
    private const int SmallDays = 5;   // 10 sessions
    private const int LargeDays = 500; // 1000 sessions

    // Upper bounds: one command checks the token's subject; the rest is the endpoint's own work.
    [Theory]
    [InlineData("day", 3)]
    [InlineData("history", 2)]
    [InlineData("summary", 2)]
    [InlineData("variability", 2)]
    [InlineData("alerts", 2)]
    [InlineData("comparison", 2)]
    [InlineData("record", 10)]
    public async Task Request_UsesTheSameBoundedNumberOfCommands_For10And1000Sessions(string endpoint, int bound)
    {
        var small = await CountAsync(endpoint, SmallDays);
        var large = await CountAsync(endpoint, LargeDays);

        output.WriteLine($"{endpoint}: {small} commands with {SmallDays * 2} sessions, {large} with {LargeDays * 2}");
        small.ShouldBeGreaterThan(1, "the probe must see the request's commands");
        large.ShouldBe(small);
        large.ShouldBeLessThanOrEqualTo(bound);
    }

    private async Task<int> CountAsync(string endpoint, int days)
    {
        var user = await TestUser.CreateAsync(fixture.Api);
        await BulkData.InsertHistoryAsync(fixture, user.Id, days, flat: true);
        await InsertAlertsAsync(user.Id, days * 2);
        var range = $"from={BulkData.FirstDay(days):yyyy-MM-dd}&to={BulkData.LastDay:yyyy-MM-dd}";

        using var probe = new SqlCommandProbe();
        using var response = endpoint switch
        {
            "record" => await user.Client.PostAsJsonAsync(
                "/api/readings", Http.Reading($"{BulkData.LastDay.AddDays(1):yyyy-MM-dd}", systolic: 120, diastolic: 78)),
            _ => await user.Client.GetAsync(new Uri(endpoint switch
            {
                "day" => $"/api/days/{BulkData.LastDay:yyyy-MM-dd}",
                "history" => $"/api/history?{range}",
                "summary" => $"/api/stats/summary?{range}",
                "variability" => $"/api/stats/variability?{range}",
                "alerts" => "/api/alerts",
                "comparison" => $"/api/analysis/detector-comparison?{range}",
                _ => throw new ArgumentOutOfRangeException(nameof(endpoint), endpoint, null),
            }, UriKind.Relative)),
        };

        response.StatusCode.ShouldBe(endpoint == "record" ? HttpStatusCode.Created : HttpStatusCode.OK);
        return probe.Commands.Count;
    }

    private Task<int> InsertAlertsAsync(Guid user, int count) => fixture.ExecuteAsync(
        """
        INSERT INTO bp.Alert (Id, UserId, DetectorId, Type, Severity, Status, WindowFrom, WindowTo, OccurredAtUtc, CreatedAtUtc, Explanation, Evidence, DedupKey)
        SELECT TOP (@count) NEWID(), @user, 'jump-vs-baseline', 3, 1, 1, d.LocalDate, d.LocalDate, d.LocalDate, d.LocalDate, 'bulk', '{}', CONCAT('bulk-', CAST(s.Id AS char(36)))
        FROM bp.MeasurementDay AS d JOIN bp.Session AS s ON s.DayId = d.Id
        WHERE d.UserId = @user
        """,
        new { user, count });
}
