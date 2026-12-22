using System.Net;
using System.Net.Http.Json;
using BpBastion.Application.Privacy;
using BpBastion.IntegrationTests.Support;

namespace BpBastion.IntegrationTests.Api;

/// <summary>ADR 0042: no account and no health data without the current consent; withdrawal applies at once.</summary>
[Collection(BpSuite.Name)]
public sealed class HealthConsentTests(BpFixture fixture)
{
    private const string Date = "2025-06-09";

    [Theory]
    [InlineData(null, "consent.required")]
    [InlineData("2000-01-01", "consent.outdated_version")]
    public async Task Register_WithoutTheCurrentConsent_CreatesNoAccount(string? version, string code)
    {
        using var client = fixture.Api.CreateApiClient();
        var email = $"it-{Guid.NewGuid():N}@example.test";

        using var response = await client.PostAsJsonAsync(
            "/api/auth/register",
            new { email, displayName = "New", password = TestUser.TestPassword, healthConsentVersion = version });

        await response.ShouldBeProblemAsync(HttpStatusCode.BadRequest, code);
        (await fixture.ScalarAsync<int>("SELECT COUNT(*) FROM auth.[User] WHERE Email = @email", new { email })).ShouldBe(0);
    }

    [Fact]
    public async Task Register_RecordsVersionAndTime_AndTheExportShowsThem()
    {
        var user = await TestUser.CreateAsync(fixture.Api);

        var status = await user.Client.GetJsonAsync("/api/me/consent");
        var export = await user.Client.GetJsonAsync("/api/me/export");

        status.GetProperty("granted").GetBoolean().ShouldBeTrue();
        status.GetProperty("grantedVersion").GetString().ShouldBe(HealthDataConsentPolicy.CurrentVersion);
        var consent = export.GetProperty("consents").EnumerateArray().ShouldHaveSingleItem();
        consent.GetProperty("version").GetString().ShouldBe(HealthDataConsentPolicy.CurrentVersion);
        consent.GetProperty("grantedAtUtc").GetString().ShouldNotBeNullOrWhiteSpace();
        consent.GetProperty("withdrawnAtUtc").ValueKind.ShouldBe(System.Text.Json.JsonValueKind.Null);
    }

    [Theory]
    [InlineData("/api/days/2025-06-09")]
    [InlineData("/api/history?from=2025-06-01&to=2025-06-09")]
    [InlineData("/api/stats/summary?from=2025-06-01&to=2025-06-09")]
    [InlineData("/api/alerts")]
    [InlineData("/api/reports")]
    public async Task Withdrawal_ClosesEveryHealthDataRead_ForTheSameAccessToken(string url)
    {
        var user = await TestUser.CreateAsync(fixture.Api);

        using var withdrawn = await user.Client.DeleteAsync(new Uri("/api/me/consent", UriKind.Relative));
        using var read = await user.Client.GetAsync(new Uri(url, UriKind.Relative));

        withdrawn.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        await read.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "consent.required");
    }

    [Fact]
    public async Task Withdrawal_BlocksWrites_KeepsExport_AndCanBeUndone()
    {
        var user = await TestUser.CreateAsync(fixture.Api);
        await user.Client.RecordAsync(Http.Reading(Date));
        using (await user.Client.DeleteAsync(new Uri("/api/me/consent", UriKind.Relative)))
        {
        }

        using var write = await user.Client.PostAsJsonAsync("/api/readings", Http.Reading(Date, "evening"));
        var export = await user.Client.GetJsonAsync("/api/me/export");
        using var granted = await user.Client.PostAsJsonAsync("/api/me/consent", new { version = HealthDataConsentPolicy.CurrentVersion });
        await user.Client.RecordAsync(Http.Reading(Date, "evening"));
        var history = await user.Client.GetJsonAsync("/api/me/export");

        await write.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "consent.required");
        export.GetProperty("readings").GetArrayLength().ShouldBe(1);
        granted.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        history.GetProperty("consents").GetArrayLength().ShouldBe(2);
    }

    [Fact]
    public async Task AccountFromBeforeConsent_IsAskedAndCanGiveIt()
    {
        var user = await TestUser.CreateAsync(fixture.Api);
        await fixture.ExecuteAsync("DELETE FROM auth.HealthDataConsent WHERE UserId = @Id", new { user.Id });

        var status = await user.Client.GetJsonAsync("/api/me/consent");
        using var outdated = await user.Client.PostAsJsonAsync("/api/me/consent", new { version = "2000-01-01" });
        using var granted = await user.Client.PostAsJsonAsync("/api/me/consent", new { version = HealthDataConsentPolicy.CurrentVersion });
        using var twice = await user.Client.PostAsJsonAsync("/api/me/consent", new { version = HealthDataConsentPolicy.CurrentVersion });

        status.GetProperty("granted").GetBoolean().ShouldBeFalse();
        await outdated.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "consent.outdated_version");
        granted.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        twice.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await fixture.ScalarAsync<int>("SELECT COUNT(*) FROM auth.HealthDataConsent WHERE UserId = @Id", new { user.Id })).ShouldBe(1);
    }
}
