using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BpBastion.Infrastructure.Identity;
using BpBastion.IntegrationTests.Support;

namespace BpBastion.IntegrationTests.Api;

/// <summary>Refresh-token rotation and revocation (ADR 0016).</summary>
[Collection(BpSuite.Name)]
public sealed class AuthSessionTests(BpFixture fixture)
{
    [Fact]
    public async Task Refresh_RotatesTheToken_AndReuseOfTheOldOneRevokesTheWholeFamily()
    {
        var user = await TestUser.CreateAsync(fixture.Api);

        using var rotated = await RefreshAsync(user.RefreshCookie);
        rotated.StatusCode.ShouldBe(HttpStatusCode.OK);
        var next = Http.RefreshCookieOf(rotated);
        using var reused = await RefreshAsync(user.RefreshCookie);
        using var successor = await RefreshAsync(next);

        next.ShouldNotBe(user.RefreshCookie);
        await reused.ShouldBeProblemAsync(HttpStatusCode.Unauthorized, "auth.invalid_refresh_token");
        await successor.ShouldBeProblemAsync(HttpStatusCode.Unauthorized, "auth.invalid_refresh_token");
    }

    [Fact]
    public async Task Refresh_OfOneTokenInParallel_LeavesNoUsableTokenBehind()
    {
        // Repeated, because a single round can pass by luck of the ordering.
        for (var round = 0; round < 10; round++)
        {
            var user = await TestUser.CreateAsync(fixture.Api);

            var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => RefreshAsync(user.RefreshCookie)));
            var winner = responses.Where(r => r.StatusCode == HttpStatusCode.OK).ToList().ShouldHaveSingleItem();
            using var successor = await RefreshAsync(Http.RefreshCookieOf(winner));

            await successor.ShouldBeProblemAsync(HttpStatusCode.Unauthorized, "auth.invalid_refresh_token");
            Array.ForEach(responses, r => r.Dispose());
        }
    }

    [Fact]
    public async Task ConfirmingANewEmail_EndsEverySession()
    {
        var user = await TestUser.CreateAsync(fixture.Api);
        using var anonymous = fixture.Api.CreateApiClient();
        using var login = await anonymous.PostAsJsonAsync("/api/auth/login", new { email = user.Email, password = user.Password });
        var otherSession = Http.RefreshCookieOf(login);
        var address = $"moved-{Guid.NewGuid():N}@example.test";

        using var changed = await user.Client.PutAsJsonAsync("/api/settings", new
        {
            timeZoneId = "Europe/Warsaw",
            morningSlotTime = "07:00:00",
            eveningSlotTime = "20:00:00",
            graceMinutes = 120,
            thresholds = new
            {
                normalSystolicBelow = 130,
                normalDiastolicBelow = 80,
                elevatedSystolicFrom = 135,
                elevatedDiastolicFrom = 85,
                criticalSystolicFrom = 180,
                criticalDiastolicFrom = 110,
            },
            reminderOptOut = false,
            displayName = "Integration",
            email = address,
            currentPassword = user.Password,
        });
        var token = await Accounts.LinkTokenAsync(fixture.Api.Services, address, AccountTokenPurpose.EmailChange);
        using var confirmed = await anonymous.PostAsJsonAsync("/api/auth/confirm-email", new { token, password = user.Password });
        confirmed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        using var other = await RefreshAsync(otherSession);
        using var own = await RefreshAsync(user.RefreshCookie);

        changed.StatusCode.ShouldBe(HttpStatusCode.OK);
        await other.ShouldBeProblemAsync(HttpStatusCode.Unauthorized, "auth.invalid_refresh_token");
        await own.ShouldBeProblemAsync(HttpStatusCode.Unauthorized, "auth.invalid_refresh_token");
    }

    [Fact]
    public async Task Refresh_WithoutTheCsrfHeader_IsRejected_AndDoesNotConsumeTheToken()
    {
        var user = await TestUser.CreateAsync(fixture.Api);

        using var forged = await RefreshAsync(user.RefreshCookie, csrfHeader: false);
        using var genuine = await RefreshAsync(user.RefreshCookie);

        await forged.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "request.csrf_header_missing");
        genuine.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Logout_RevokesTheSession()
    {
        var user = await TestUser.CreateAsync(fixture.Api);
        using var client = fixture.Api.CreateApiClient();
        using var request = Post("/api/auth/logout", user.RefreshCookie, csrfHeader: true);

        using var logout = await client.SendAsync(request);
        using var after = await RefreshAsync(user.RefreshCookie);

        logout.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        await after.ShouldBeProblemAsync(HttpStatusCode.Unauthorized, "auth.invalid_refresh_token");
    }

    [Fact]
    public async Task Login_SetsAHardenedRefreshCookie()
    {
        var user = await TestUser.CreateAsync(fixture.Api);
        using var client = fixture.Api.CreateApiClient();

        using var login = await client.PostAsJsonAsync("/api/auth/login", new { email = user.Email, password = user.Password });

        var attributes = login.Headers.GetValues("Set-Cookie").Single().ToLowerInvariant().Split("; ");
        attributes.ShouldContain("httponly");
        attributes.ShouldContain("secure");
        attributes.ShouldContain("samesite=strict");
        attributes.ShouldContain("path=/api/auth");
    }

    [Fact]
    public async Task AccessToken_WithATamperedSignature_IsRejected()
    {
        var user = await TestUser.CreateAsync(fixture.Api);
        using var client = fixture.Api.CreateApiClient();
        var signatureStart = user.AccessToken.LastIndexOf('.') + 1;
        var flipped = user.AccessToken[signatureStart] == 'A' ? 'B' : 'A';
        var forged = user.AccessToken[..signatureStart] + flipped + user.AccessToken[(signatureStart + 1)..];
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", forged);

        using var response = await client.GetAsync(new Uri("/api/settings", UriKind.Relative));

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    private static HttpRequestMessage Post(string url, string cookie, bool csrfHeader)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.Add("Cookie", cookie);
        if (csrfHeader)
        {
            request.Headers.Add("X-BP-CSRF", "1");
        }

        return request;
    }

    private async Task<HttpResponseMessage> RefreshAsync(string cookie, bool csrfHeader = true)
    {
        using var client = fixture.Api.CreateApiClient();
        using var request = Post("/api/auth/refresh", cookie, csrfHeader);
        return await client.SendAsync(request);
    }
}
