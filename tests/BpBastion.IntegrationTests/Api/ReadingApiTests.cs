using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using BpBastion.IntegrationTests.Support;

namespace BpBastion.IntegrationTests.Api;

/// <summary>Record, correct and remove through HTTP on the real database, and the error contract (ADR 0005).</summary>
[Collection(BpSuite.Name)]
public sealed class ReadingApiTests(BpFixture fixture)
{
    private const string Date = "2025-04-07";

    [Fact]
    public async Task Record_ThenGetDay_ReturnsTheStoredSessionAndItsAverage()
    {
        var user = await TestUser.CreateAsync(fixture.Api);

        using var first = await user.Client.PostAsJsonAsync("/api/readings", Http.Reading(Date, systolic: 130, diastolic: 84, pulse: 70, note: "after coffee"));
        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        first.Headers.Location!.OriginalString.ShouldBe($"/api/days/{Date}");
        await user.Client.RecordAsync(Http.Reading(Date, systolic: 120, diastolic: 76, pulse: null));

        var day = await user.Client.GetJsonAsync($"/api/days/{Date}");
        var morning = day.GetProperty("slots")[0];
        morning.GetProperty("status").GetString().ShouldBe("done");
        morning.GetProperty("average").GetProperty("systolic").GetDecimal().ShouldBe(125m);
        morning.GetProperty("average").GetProperty("diastolic").GetDecimal().ShouldBe(80m);
        morning.GetProperty("average").GetProperty("pulse").GetDecimal().ShouldBe(70m);
        var stored = morning.GetProperty("readings")[0];
        stored.GetProperty("note").GetString().ShouldBe("after coffee");
        stored.GetProperty("isBackfilled").GetBoolean().ShouldBeTrue();
        day.GetProperty("slots")[1].GetProperty("status").GetString().ShouldBe("overdue");
    }

    [Fact]
    public async Task Correct_ReplacesAllValues_AndRemoveDeletesTheReading()
    {
        var user = await TestUser.CreateAsync(fixture.Api);
        var id = await user.Client.RecordAsync(Http.Reading(Date, note: "typo"));

        using var corrected = await user.Client.PutAsJsonAsync($"/api/readings/{id}", new { systolic = 133, diastolic = 86 });
        var afterCorrect = (await user.Client.GetJsonAsync($"/api/days/{Date}")).GetProperty("slots")[0].GetProperty("readings")[0];
        using var removed = await user.Client.DeleteAsync(new Uri($"/api/readings/{id}", UriKind.Relative));
        var afterRemove = (await user.Client.GetJsonAsync($"/api/days/{Date}")).GetProperty("slots")[0];
        using var again = await user.Client.DeleteAsync(new Uri($"/api/readings/{id}", UriKind.Relative));

        corrected.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        afterCorrect.GetProperty("systolic").GetInt32().ShouldBe(133);
        afterCorrect.GetProperty("pulse").ValueKind.ShouldBe(System.Text.Json.JsonValueKind.Null);
        afterCorrect.GetProperty("note").ValueKind.ShouldBe(System.Text.Json.JsonValueKind.Null);
        removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        afterRemove.GetProperty("readings").GetArrayLength().ShouldBe(0);
        await again.ShouldBeProblemAsync(HttpStatusCode.NotFound, "measurement.reading_not_found");
    }

    [Theory]
    [InlineData(261, 80, 66, 0, "measurement.systolic_out_of_range")]
    [InlineData(120, 29, 66, 0, "measurement.diastolic_out_of_range")]
    [InlineData(100, 100, 66, 0, "measurement.systolic_not_above_diastolic")]
    [InlineData(120, 80, 221, 0, "measurement.pulse_out_of_range")]
    [InlineData(120, 80, 66, 501, "measurement.note_too_long")]
    public async Task Record_ImplausibleValues_IsAProblemWithTheDomainCode(int systolic, int diastolic, int pulse, int noteLength, string code)
    {
        var user = await TestUser.CreateAsync(fixture.Api);

        using var response = await user.Client.PostAsJsonAsync(
            "/api/readings", Http.Reading(Date, systolic: systolic, diastolic: diastolic, pulse: pulse, note: new string('n', noteLength)));

        await response.ShouldBeProblemAsync(HttpStatusCode.BadRequest, code);
    }

    [Theory]
    [InlineData("""{"date":"2025-04-07","slot":"morning","systolic":120,"diastolic":80,"userId":"11111111-1111-1111-1111-111111111111"}""")]
    [InlineData("""{"date":"2025-04-07","slot":"morning","diastolic":80}""")]
    [InlineData("""{"date":"2025-04-07","slot":"morning","systolic":"120","diastolic":80}""")]
    [InlineData("""{"date":"2025-04-07","slot":1,"systolic":120,"diastolic":80}""")]
    [InlineData("""{"date":""")]
    public async Task Record_MalformedBody_IsRejectedByStrictBinding(string body)
    {
        var user = await TestUser.CreateAsync(fixture.Api);

        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var response = await user.Client.PostAsync(new Uri("/api/readings", UriKind.Relative), content);

        await response.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "request.malformed");
    }

    [Fact]
    public async Task Record_FourthReadingOfASession_IsAConflict()
    {
        var user = await TestUser.CreateAsync(fixture.Api);
        for (var i = 0; i < 3; i++)
        {
            await user.Client.RecordAsync(Http.Reading(Date));
        }

        using var response = await user.Client.PostAsJsonAsync("/api/readings", Http.Reading(Date));

        await response.ShouldBeProblemAsync(HttpStatusCode.Conflict, "measurement.session_full");
    }

    [Fact]
    public async Task Record_ForAFutureDay_IsRejected()
    {
        var user = await TestUser.CreateAsync(fixture.Api);
        var future = DateTime.UtcNow.AddDays(10).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        using var response = await user.Client.PostAsJsonAsync("/api/readings", Http.Reading(future));

        await response.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "measurement.reading_in_future");
    }

    [Theory]
    [InlineData("/api/history?from=2025-05-01&to=2025-04-01", "stats.range_inverted")]
    [InlineData("/api/stats/summary?from=2015-01-01&to=2025-01-01", "stats.range_too_long")]
    [InlineData("/api/alerts?status=nope", "alerts.invalid_status")]
    public async Task Read_InvalidQuery_IsAProblem(string url, string code)
    {
        var user = await TestUser.CreateAsync(fixture.Api);

        using var response = await user.Client.GetAsync(new Uri(url, UriKind.Relative));

        await response.ShouldBeProblemAsync(HttpStatusCode.BadRequest, code);
    }
}
