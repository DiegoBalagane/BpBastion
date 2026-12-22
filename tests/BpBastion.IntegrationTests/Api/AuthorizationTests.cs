using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using BpBastion.Application.Reports;
using BpBastion.Domain.Common;
using BpBastion.IntegrationTests.Support;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace BpBastion.IntegrationTests.Api;

/// <summary>NFR-SEC: no anonymous access, and user B can never read, change or download anything of user A.</summary>
[Collection(BpSuite.Name)]
public sealed partial class AuthorizationTests(BpFixture fixture)
{
    private const string Date = "2025-05-12";
    private const string Range = "from=2025-05-01&to=2025-05-31";

    [Fact]
    public async Task EveryEndpointNotMarkedAnonymous_Answers401WithoutCredentials()
    {
        using var client = fixture.Api.CreateApiClient();
        var endpoints = fixture.Api.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToList();
        var anonymous = new List<string>();
        var checkedCount = 0;

        foreach (var endpoint in endpoints)
        {
            var route = "/" + endpoint.RoutePattern.RawText!.Trim('/');
            if (endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            {
                anonymous.Add(route);
                continue;
            }

            foreach (var method in endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods)
            {
                var url = RouteParameter().Replace(route, m => m.Value.Contains("date", StringComparison.Ordinal) ? Date : Guid.NewGuid().ToString());
                using var request = new HttpRequestMessage(new HttpMethod(method), url);
                using var response = await client.SendAsync(request);

                response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized, $"{method} {route}");
                checkedCount++;
            }
        }

        checkedCount.ShouldBeGreaterThanOrEqualTo(20);
        // The complete anonymous surface: adding to it must be a deliberate change of this list.
        anonymous.Order(StringComparer.Ordinal).ShouldBe(
        [
            "/api/auth/config",
            "/api/auth/confirm-email",
            "/api/auth/forgot-password",
            "/api/auth/login",
            "/api/auth/logout",
            "/api/auth/refresh",
            "/api/auth/register",
            "/api/auth/resend-confirmation",
            "/api/auth/reset-password",
            "/api/dev/{**path}",
            "/health/live",
            "/health/ready",
        ]);
    }

    [Fact]
    public async Task AdminEndpoint_ForAnOrdinaryUser_IsForbidden()
    {
        var user = await TestUser.CreateAsync(fixture.Api);

        using var response = await user.Client.PostAsync(new Uri("/api/admin/queues/reminders/replay", UriKind.Relative), null);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task OtherUser_CannotCorrectOrRemoveAReading()
    {
        var owner = await TestUser.CreateAsync(fixture.Api);
        var intruder = await TestUser.CreateAsync(fixture.Api);
        var id = await owner.Client.RecordAsync(Http.Reading(Date, systolic: 128, diastolic: 82));

        using var put = await intruder.Client.PutAsJsonAsync($"/api/readings/{id}", new { systolic = 200, diastolic = 120 });
        using var delete = await intruder.Client.DeleteAsync(new Uri($"/api/readings/{id}", UriKind.Relative));

        await put.ShouldBeProblemAsync(HttpStatusCode.NotFound, "measurement.reading_not_found");
        await delete.ShouldBeProblemAsync(HttpStatusCode.NotFound, "measurement.reading_not_found");
        var reading = (await owner.Client.GetJsonAsync($"/api/days/{Date}")).GetProperty("slots")[0].GetProperty("readings")[0];
        reading.GetProperty("systolic").GetInt32().ShouldBe(128);
    }

    [Fact]
    public async Task OtherUser_SeesNothingOfTheOwnersDataInAnyReadEndpoint()
    {
        var owner = await TestUser.CreateAsync(fixture.Api);
        var intruder = await TestUser.CreateAsync(fixture.Api);
        const string Note = "owner-private-note";
        await owner.Client.RecordAsync(Http.Reading(Date, systolic: 191, diastolic: 114, note: Note)); // raises an alert

        // Control: the owner does see the data, so empty answers below are not vacuous.
        (await owner.Client.GetJsonAsync($"/api/history?{Range}")).GetProperty("sessions").GetArrayLength().ShouldBe(1);
        (await owner.Client.GetJsonAsync($"/api/alerts")).GetArrayLength().ShouldBeGreaterThan(0);

        var day = await intruder.Client.GetJsonAsync($"/api/days/{Date}");
        var history = await intruder.Client.GetJsonAsync($"/api/history?{Range}");
        var summary = await intruder.Client.GetJsonAsync($"/api/stats/summary?{Range}");
        var variability = await intruder.Client.GetJsonAsync($"/api/stats/variability?{Range}");
        var comparison = await intruder.Client.GetJsonAsync($"/api/analysis/detector-comparison?{Range}");
        var alerts = await intruder.Client.GetJsonAsync("/api/alerts");
        var export = await intruder.Client.GetStringAsync(new Uri("/api/me/export", UriKind.Relative));

        day.GetProperty("slots")[0].GetProperty("readings").GetArrayLength().ShouldBe(0);
        history.GetProperty("sessions").GetArrayLength().ShouldBe(0);
        history.GetProperty("days").GetArrayLength().ShouldBe(0);
        summary.GetProperty("range").GetProperty("readingCount").GetInt32().ShouldBe(0);
        summary.GetProperty("last30Days").GetProperty("readingCount").GetInt32().ShouldBe(0);
        summary.GetProperty("percentiles").GetProperty("sessionCount").GetInt32().ShouldBe(0);
        variability.GetProperty("daysWithData").GetInt32().ShouldBe(0);
        comparison.GetProperty("days").GetArrayLength().ShouldBe(0);
        alerts.GetArrayLength().ShouldBe(0);
        export.ShouldNotContain(Note);
        export.ShouldNotContain(owner.Email);
    }

    [Fact]
    public async Task OtherUser_CannotAcknowledgeAnAlert()
    {
        var owner = await TestUser.CreateAsync(fixture.Api);
        var intruder = await TestUser.CreateAsync(fixture.Api);
        await owner.Client.RecordAsync(Http.Reading(Date, systolic: 190, diastolic: 115));
        var alertId = (await owner.Client.GetJsonAsync("/api/alerts"))[0].GetProperty("id").GetGuid();

        using var response = await intruder.Client.PostAsync(new Uri($"/api/alerts/{alertId}/acknowledge", UriKind.Relative), null);

        await response.ShouldBeProblemAsync(HttpStatusCode.NotFound, "alerts.not_found");
        (await owner.Client.GetJsonAsync("/api/alerts?status=open")).GetArrayLength().ShouldBeGreaterThan(0);
        using var own = await owner.Client.PostAsync(new Uri($"/api/alerts/{alertId}/acknowledge", UriKind.Relative), null);
        own.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task OtherUser_CannotSeeDownloadOrHijackAReport()
    {
        var owner = await TestUser.CreateAsync(fixture.Api);
        var intruder = await TestUser.CreateAsync(fixture.Api);
        var reportId = Guid.NewGuid();
        var request = new { from = "2025-05-01", to = "2025-05-31", reportId };
        using (var accepted = await owner.Client.PostAsJsonAsync("/api/reports", request))
        {
            accepted.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        }

        await CompleteReportAsync(owner.Id, reportId);

        using var status = await intruder.Client.GetAsync(new Uri($"/api/reports/{reportId}", UriKind.Relative));
        using var download = await intruder.Client.GetAsync(new Uri($"/api/reports/{reportId}/download", UriKind.Relative));
        using var reuse = await intruder.Client.PostAsJsonAsync("/api/reports", request);
        var list = await intruder.Client.GetJsonAsync("/api/reports");
        using var own = await owner.Client.GetAsync(new Uri($"/api/reports/{reportId}/download", UriKind.Relative));

        await status.ShouldBeProblemAsync(HttpStatusCode.NotFound, "reports.not_found");
        await download.ShouldBeProblemAsync(HttpStatusCode.NotFound, "reports.not_found");
        await reuse.ShouldBeProblemAsync(HttpStatusCode.Conflict, "reports.id_conflict");
        list.GetArrayLength().ShouldBe(0);
        own.StatusCode.ShouldBe(HttpStatusCode.OK);
        own.Content.Headers.ContentType!.MediaType.ShouldBe("application/pdf");
        (await own.Content.ReadAsStringAsync()).ShouldBe("%PDF-owner");
    }

    /// <summary>Stands in for the Worker: stores a file and marks the saga completed.</summary>
    private async Task CompleteReportAsync(Guid owner, Guid reportId)
    {
        var storage = fixture.Api.Services.GetRequiredService<IReportStorage>();
        var key = await storage.SaveAsync(new UserId(owner), reportId, ReportArtifact.Pdf, "%PDF-owner"u8.ToArray(), CancellationToken.None);
        await fixture.ExecuteAsync(
            "UPDATE bp.ReportSagaState SET CurrentState = 'Completed', PdfKey = @key, CompletedAtUtc = SYSUTCDATETIME() WHERE CorrelationId = @reportId",
            new { key, reportId = reportId.ToString("D", CultureInfo.InvariantCulture) });
    }

    [GeneratedRegex(@"\{[^}]+\}")]
    private static partial Regex RouteParameter();
}
