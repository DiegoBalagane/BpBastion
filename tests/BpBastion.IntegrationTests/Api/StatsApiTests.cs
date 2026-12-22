using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BpBastion.IntegrationTests.Support;

namespace BpBastion.IntegrationTests.Api;

/// <summary>The numbers of <c>GET /api/stats/summary</c> against values worked out by hand (BR-5, BR-6, BR-10, BR-11).</summary>
[Collection(BpSuite.Name)]
public sealed class StatsApiTests(BpFixture fixture)
{
    private const string Url = "/api/stats/summary?from=2025-06-01&to=2025-06-30";

    [Fact]
    public async Task Summary_MatchesHandComputedValues()
    {
        var user = await CreateUserWithThreeDaysAsync();

        var summary = await user.Client.GetJsonAsync(Url);

        var range = summary.GetProperty("range");
        Numbers(range, "daysWithData", "sessionCount", "readingCount").ShouldBe([3, 4, 5]);
        Numbers(range, "systolic", "diastolic", "pulse", "pulsePressure").ShouldBe([132.8m, 82.2m, 66m, 50.6m]);
        // Only 20 June has both slots: 121/72 in the morning, 140/90 in the evening.
        Numbers(range, "daysWithBothSlots", "morningEveningSystolicDiff", "morningEveningDiastolicDiff").ShouldBe([1, -19m, -18m]);

        // Daily means 150/95, 127.33/78 and 132/82.
        Numbers(summary.GetProperty("classes"), "normal", "borderline", "elevated").ShouldBe([1, 1, 1]);

        // 30 days: 2 June is the first day with data and is left out of the average, not of the completeness.
        var month = summary.GetProperty("last30Days");
        month.GetProperty("excludedDate").GetString().ShouldBe("2025-06-02");
        Numbers(month, "daysWithData", "readingCount", "includedReadingCount").ShouldBe([3, 5, 4]);
        Numbers(month, "systolic", "diastolic", "completeness").ShouldBe([128.5m, 79m, 0.0417m]);
        month.GetProperty("classification").GetString().ShouldBe("normal");
        month.GetProperty("isPreliminary").GetBoolean().ShouldBeTrue();

        // 7 days: the only day with data is the excluded one, so there is no average to classify.
        var week = summary.GetProperty("last7Days");
        week.GetProperty("excludedDate").GetString().ShouldBe("2025-06-28");
        week.GetProperty("systolic").ValueKind.ShouldBe(JsonValueKind.Null);
        week.GetProperty("classification").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task Summary_ClassifiesWithTheUsersOwnThresholds()
    {
        var user = await CreateUserWithThreeDaysAsync();
        using var saved = await user.Client.PutAsJsonAsync("/api/settings", new
        {
            timeZoneId = "Europe/Warsaw",
            morningSlotTime = "07:00:00",
            eveningSlotTime = "20:00:00",
            graceMinutes = 120,
            thresholds = new
            {
                normalSystolicBelow = 125,
                normalDiastolicBelow = 80,
                elevatedSystolicFrom = 131,
                elevatedDiastolicFrom = 85,
                criticalSystolicFrom = 180,
                criticalDiastolicFrom = 110,
            },
            reminderOptOut = false,
            displayName = "Integration",
            email = user.Email,
        });
        saved.StatusCode.ShouldBe(HttpStatusCode.OK);

        var summary = await user.Client.GetJsonAsync(Url);

        Numbers(summary.GetProperty("classes"), "normal", "borderline", "elevated").ShouldBe([0, 1, 2]);
        summary.GetProperty("last30Days").GetProperty("classification").GetString().ShouldBe("borderline");
    }

    [Fact]
    public async Task Summary_ThirtyDayAverage_StopsBeingPreliminaryAtTwelveIncludedReadings()
    {
        var user = await TestUser.CreateAsync(fixture.Api);
        await user.Client.RecordAsync(Http.Reading("2025-06-10")); // the excluded first day
        for (var i = 0; i < 11; i++)
        {
            await user.Client.RecordAsync(Http.Reading($"2025-06-{11 + (i / 3):00}"));
        }

        var eleven = (await user.Client.GetJsonAsync(Url)).GetProperty("last30Days");
        await user.Client.RecordAsync(Http.Reading("2025-06-14"));
        var twelve = (await user.Client.GetJsonAsync(Url)).GetProperty("last30Days");

        eleven.GetProperty("includedReadingCount").GetInt32().ShouldBe(11);
        eleven.GetProperty("isPreliminary").GetBoolean().ShouldBeTrue();
        twelve.GetProperty("includedReadingCount").GetInt32().ShouldBe(12);
        twelve.GetProperty("isPreliminary").GetBoolean().ShouldBeFalse();
    }

    private static decimal[] Numbers(JsonElement element, params string[] names) =>
        [.. names.Select(n => element.GetProperty(n).GetDecimal())];

    private async Task<TestUser> CreateUserWithThreeDaysAsync()
    {
        var user = await TestUser.CreateAsync(fixture.Api);
        await user.Client.RecordAsync(Http.Reading("2025-06-02", systolic: 150, diastolic: 95));
        await user.Client.RecordAsync(Http.Reading("2025-06-20", systolic: 120, diastolic: 70));
        await user.Client.RecordAsync(Http.Reading("2025-06-20", systolic: 122, diastolic: 74));
        await user.Client.RecordAsync(Http.Reading("2025-06-20", slot: "evening", systolic: 140, diastolic: 90));
        await user.Client.RecordAsync(Http.Reading("2025-06-28", systolic: 132, diastolic: 82));
        return user;
    }
}
