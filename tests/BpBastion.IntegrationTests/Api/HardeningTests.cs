using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BpBastion.IntegrationTests.Support;

namespace BpBastion.IntegrationTests.Api;

/// <summary>Rate limits, body size, security headers and the Development-only surface.</summary>
[Collection(BpSuite.Name)]
public sealed class HardeningTests(BpFixture fixture)
{
    private const string Date = "2025-06-02";

    [Fact]
    public async Task Writes_OverTheLimit_Get429WithRetryAfter_PerUser()
    {
        using var api = fixture.NewFactory(overrides: new Dictionary<string, string?> { ["RateLimiting:Writes:PermitLimit"] = "2" });
        var first = await TestUser.CreateAsync(api);
        var second = await TestUser.CreateAsync(api);
        await first.Client.RecordAsync(Http.Reading(Date));
        await first.Client.RecordAsync(Http.Reading(Date));

        using var limited = await first.Client.PostAsJsonAsync("/api/readings", Http.Reading(Date));
        using var otherUser = await second.Client.PostAsJsonAsync("/api/readings", Http.Reading(Date));

        await limited.ShouldBeProblemAsync(HttpStatusCode.TooManyRequests, "rate_limit.exceeded");
        limited.Headers.RetryAfter!.Delta!.Value.ShouldBeInRange(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(60));
        otherUser.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Reads_OverTheLimit_Get429_PerUser_AndWritesDoNotCount()
    {
        using var api = fixture.NewFactory(overrides: new Dictionary<string, string?> { ["RateLimiting:Reads:PermitLimit"] = "2" });
        var first = await TestUser.CreateAsync(api);
        var second = await TestUser.CreateAsync(api);
        var day = new Uri($"/api/days/{Date}", UriKind.Relative);
        await first.Client.GetJsonAsync(day.OriginalString);
        await first.Client.GetJsonAsync(day.OriginalString);

        using var limited = await first.Client.GetAsync(day);
        using var write = await first.Client.PostAsJsonAsync("/api/readings", Http.Reading(Date));
        using var otherUser = await second.Client.GetAsync(day);

        await limited.ShouldBeProblemAsync(HttpStatusCode.TooManyRequests, "rate_limit.exceeded");
        write.StatusCode.ShouldBe(HttpStatusCode.Created);
        otherUser.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Export_OverItsOwnLimit_Gets429()
    {
        using var api = fixture.NewFactory(overrides: new Dictionary<string, string?> { ["RateLimiting:Export:PermitLimit"] = "1" });
        var user = await TestUser.CreateAsync(api);
        var export = new Uri("/api/me/export", UriKind.Relative);
        using var allowed = await user.Client.GetAsync(export);

        using var limited = await user.Client.GetAsync(export);
        using var otherRead = await user.Client.GetAsync(new Uri($"/api/days/{Date}", UriKind.Relative));

        allowed.StatusCode.ShouldBe(HttpStatusCode.OK);
        await limited.ShouldBeProblemAsync(HttpStatusCode.TooManyRequests, "rate_limit.exceeded");
        otherRead.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Login_OverThePerAddressLimit_Gets429()
    {
        using var api = fixture.NewFactory(overrides: new Dictionary<string, string?> { ["RateLimiting:Auth:PermitLimit"] = "2" });
        using var client = api.CreateApiClient();
        var body = new { email = "nobody@example.test", password = "wrong-password-123" };
        for (var i = 0; i < 2; i++)
        {
            using var allowed = await client.PostAsJsonAsync("/api/auth/login", body);
            await allowed.ShouldBeProblemAsync(HttpStatusCode.Unauthorized, "auth.invalid_credentials");
        }

        using var limited = await client.PostAsJsonAsync("/api/auth/login", body);

        await limited.ShouldBeProblemAsync(HttpStatusCode.TooManyRequests, "rate_limit.exceeded");
    }

    [Fact]
    public async Task Body_Over16KiB_Gets413()
    {
        var user = await TestUser.CreateAsync(fixture.Api);
        // The limit is a Kestrel setting, which the in-memory test server ignores: this one test needs a real socket.
        using var api = fixture.NewFactory();
        api.UseKestrel(0);
        using var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", user.AccessToken);

        using var small = await client.PostAsJsonAsync("/api/readings", Http.Reading(Date));
        using var large = await client.PostAsJsonAsync("/api/readings", Http.Reading(Date, note: new string('n', 20_000)));

        small.StatusCode.ShouldBe(HttpStatusCode.Created);
        await large.ShouldBeProblemAsync(HttpStatusCode.RequestEntityTooLarge, "request.too_large");
    }

    [Theory]
    [InlineData("/api/days/2025-06-02")]
    [InlineData("/api/days/not-a-date")]
    public async Task Responses_CarryTheSecurityHeaders_AlsoOnErrors(string url)
    {
        var user = await TestUser.CreateAsync(fixture.Api);

        using var response = await user.Client.GetAsync(new Uri(url, UriKind.Relative));

        response.Headers.GetValues("X-Content-Type-Options").ShouldBe(["nosniff"]);
        response.Headers.GetValues("Content-Security-Policy").ShouldBe(["default-src 'none'; frame-ancestors 'none'"]);
        response.Headers.GetValues("Referrer-Policy").ShouldBe(["no-referrer"]);
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
        response.Headers.CacheControl.Private.ShouldBeTrue();
    }

    [Theory]
    [InlineData("Testing")]
    [InlineData("Production")]
    public async Task OutsideDevelopment_TheDevSurfaceDoesNotExist_AndDevAuthCannotBeSwitchedOn(string environment)
    {
        using var api = fixture.NewFactory(environment, new Dictionary<string, string?>
        {
            ["DevAuth:Enabled"] = "true",
            ["DevAuth:UserId"] = Guid.NewGuid().ToString(),
        });
        var user = await TestUser.CreateAsync(api);
        using var anonymous = api.CreateApiClient();
        using var devAuth = api.CreateApiClient();
        devAuth.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("DevAuth");
        var seed = new Uri("/api/dev/seed?scenario=stable", UriKind.Relative);

        using var seedAnonymous = await anonymous.PostAsync(seed, null);
        using var seedSignedIn = await user.Client.PostAsync(seed, null);
        using var openApi = await user.Client.GetAsync(new Uri("/openapi/v1.json", UriKind.Relative));
        using var withDevAuth = await devAuth.GetAsync(new Uri($"/api/days/{Date}", UriKind.Relative));

        seedAnonymous.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        seedSignedIn.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        openApi.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        withDevAuth.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task InDevelopment_TheSeedEndpointExists()
    {
        // Control for the test above: the same request succeeds where the surface is meant to be.
        var devUser = Guid.NewGuid();
        using var api = fixture.NewFactory("Development", new Dictionary<string, string?> { ["DevAuth:UserId"] = devUser.ToString() });
        using var client = api.CreateApiClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("DevAuth");

        using var response = await client.PostAsync(new Uri("/api/dev/seed?scenario=stable", UriKind.Relative), null);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        // 90 days x 2 slots x 2 readings.
        (await fixture.ScalarAsync<int>("SELECT COUNT(*) FROM bp.Reading WHERE UserId = @devUser", new { devUser })).ShouldBe(360);
    }
}
