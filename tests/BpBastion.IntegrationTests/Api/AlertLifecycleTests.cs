using System.Net;
using System.Net.Http.Json;
using BpBastion.IntegrationTests.Support;

namespace BpBastion.IntegrationTests.Api;

/// <summary>BR-13/BR-14 through the API: what happens to an alert when the reading behind it changes (ADR 0015).</summary>
[Collection(BpSuite.Name)]
public sealed class AlertLifecycleTests(BpFixture fixture)
{
    private const string Date = "2025-06-16";
    private const string Comparison = "/api/analysis/detector-comparison?from=2025-06-16&to=2025-06-16";

    [Fact]
    public async Task CorrectingTheReading_WithdrawsItsOpenAlert_AndCorrectingBackReopensTheSameOne()
    {
        var user = await TestUser.CreateAsync(fixture.Api);
        var reading = await user.Client.RecordAsync(Http.Reading(Date, systolic: 190, diastolic: 100));
        var raised = await SingleAlertAsync(user);

        await CorrectAsync(user, reading, 120, 78);
        var withdrawn = await SingleAlertAsync(user);
        var daysWhileWithdrawn = (await user.Client.GetJsonAsync(Comparison)).GetProperty("days").GetArrayLength();
        await CorrectAsync(user, reading, 190, 100);
        var reopened = await SingleAlertAsync(user);

        raised.Status.ShouldBe("open");
        withdrawn.ShouldBe(raised with { Status = "superseded" });
        daysWhileWithdrawn.ShouldBe(0, "a withdrawn alert is no detection");
        reopened.ShouldBe(raised);
    }

    [Fact]
    public async Task CorrectingTheReading_LeavesAnAcknowledgedAlertAlone()
    {
        var user = await TestUser.CreateAsync(fixture.Api);
        var reading = await user.Client.RecordAsync(Http.Reading(Date, systolic: 190, diastolic: 100));
        var raised = await SingleAlertAsync(user);
        using var acknowledged = await user.Client.PostAsync(new Uri($"/api/alerts/{raised.Id}/acknowledge", UriKind.Relative), null);
        acknowledged.StatusCode.ShouldBe(HttpStatusCode.OK);

        await CorrectAsync(user, reading, 120, 78);

        (await SingleAlertAsync(user)).ShouldBe(raised with { Status = "acknowledged" });
    }

    [Fact]
    public async Task RemovingTheOnlyReading_WithdrawsItsCriticalAlert()
    {
        var user = await TestUser.CreateAsync(fixture.Api);
        var reading = await user.Client.RecordAsync(Http.Reading(Date, systolic: 190, diastolic: 100));
        var raised = await SingleAlertAsync(user);

        using var removed = await user.Client.DeleteAsync(new Uri($"/api/readings/{reading}", UriKind.Relative));

        removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await SingleAlertAsync(user)).ShouldBe(raised with { Status = "superseded" });
    }

    private static async Task CorrectAsync(TestUser user, Guid reading, int systolic, int diastolic)
    {
        using var response = await user.Client.PutAsJsonAsync($"/api/readings/{reading}", new { systolic, diastolic });
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    private static async Task<(Guid Id, string? Status)> SingleAlertAsync(TestUser user)
    {
        var alert = (await user.Client.GetJsonAsync("/api/alerts")).EnumerateArray().ShouldHaveSingleItem();
        return (alert.GetProperty("id").GetGuid(), alert.GetProperty("status").GetString());
    }
}
