using BpBastion.Application.Privacy;
using System.Net;
using System.Net.Http.Json;
using BpBastion.Infrastructure.Identity;
using BpBastion.IntegrationTests.Support;

namespace BpBastion.IntegrationTests.Api;

/// <summary>Registration, sign-in failures, lockout and e-mail change (ADR 0016).</summary>
[Collection(BpSuite.Name)]
public sealed class AccountTests(BpFixture fixture)
{
    private const string WrongPassword = "not-the-password-123";

    [Fact]
    public async Task Login_WithAWrongPasswordOrAnUnknownAddress_AnswersTheSame()
    {
        var user = await TestUser.CreateAsync(fixture.Api);

        using var wrongPassword = await LoginAsync(user.Email, WrongPassword);
        using var unknownAddress = await LoginAsync($"nobody-{Guid.NewGuid():N}@example.test", WrongPassword);

        await wrongPassword.ShouldBeProblemAsync(HttpStatusCode.Unauthorized, "auth.invalid_credentials");
        await unknownAddress.ShouldBeProblemAsync(HttpStatusCode.Unauthorized, "auth.invalid_credentials");
        (await TitleAsync(unknownAddress)).ShouldBe(await TitleAsync(wrongPassword));
        wrongPassword.Headers.Contains("Set-Cookie").ShouldBeFalse();
    }

    [Fact]
    public async Task FiveWrongPasswords_LockTheAccount_IncludingItsOpenSession()
    {
        var user = await TestUser.CreateAsync(fixture.Api);
        for (var i = 0; i < 4; i++)
        {
            using var failed = await LoginAsync(user.Email, WrongPassword);
        }

        using var stillOpen = await user.Client.GetAsync(new Uri("/api/settings", UriKind.Relative));
        using (var fifth = await LoginAsync(user.Email, WrongPassword))
        {
            fifth.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        using var correctPassword = await LoginAsync(user.Email, user.Password);
        using var accessToken = await user.Client.GetAsync(new Uri("/api/settings", UriKind.Relative));
        using var refresh = await RefreshAsync(user.RefreshCookie);

        stillOpen.StatusCode.ShouldBe(HttpStatusCode.OK);
        await correctPassword.ShouldBeProblemAsync(HttpStatusCode.Unauthorized, "auth.invalid_credentials");
        accessToken.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        await refresh.ShouldBeProblemAsync(HttpStatusCode.Unauthorized, "auth.invalid_refresh_token");
    }

    [Fact]
    public async Task Register_WithATakenAddress_LooksLikeSuccess_AndChangesNothing()
    {
        var user = await TestUser.CreateAsync(fixture.Api);
        const string otherPassword = "another-long-password-1";

        using var again = await RegisterAsync(user.Email, "Somebody else", otherPassword);
        using var withOther = await LoginAsync(user.Email, otherPassword);
        using var withOriginal = await LoginAsync(user.Email, user.Password);

        again.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        (await again.Content.ReadAsStringAsync()).ShouldBeEmpty();
        withOther.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        withOriginal.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("not-an-address", "Ala", TestUser.TestPassword, "account.invalid_email")]
    [InlineData("ala@example.test", "  ", TestUser.TestPassword, "account.invalid_display_name")]
    [InlineData("ala@example.test", "Ala", "too-short-1", "account.password_policy")]
    [InlineData("ala@example.test", "Ala", "aaaaaaaaaaaaaaaa", "account.password_policy")]
    [InlineData("ala.long@example.test", "Ala", "ala.long@example.test", "account.password_policy")]
    public async Task Register_InvalidInput_IsRejectedWithItsCode(string email, string displayName, string password, string code)
    {
        using var response = await RegisterAsync(email, displayName, password);

        await response.ShouldBeProblemAsync(HttpStatusCode.BadRequest, code);
    }

    [Theory]
    [InlineData("")]
    [InlineData("bp_refresh=unknown")]
    public async Task Refresh_WithoutAKnownToken_IsRejected(string cookie)
    {
        using var response = await RefreshAsync(cookie);

        await response.ShouldBeProblemAsync(HttpStatusCode.Unauthorized, "auth.invalid_refresh_token");
    }

    [Fact]
    public async Task EmailChange_NeedsTheCurrentPassword_AndDoesNotSayWhetherTheAddressIsTaken()
    {
        var user = await TestUser.CreateAsync(fixture.Api);
        var other = await TestUser.CreateAsync(fixture.Api);

        using var withoutPassword = await PutEmailAsync(user, NewAddress(), null);
        using var withWrongPassword = await PutEmailAsync(user, NewAddress(), WrongPassword);
        using var taken = await PutEmailAsync(user, other.Email, user.Password);

        await withoutPassword.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "account.password_required");
        await withWrongPassword.ShouldBeProblemAsync(HttpStatusCode.Unauthorized, "auth.invalid_credentials");
        taken.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await taken.ReadJsonAsync()).GetProperty("pendingEmail").ValueKind.ShouldBe(System.Text.Json.JsonValueKind.Null);
        using var login = await LoginAsync(user.Email, user.Password);
        login.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task EmailChange_MovesTheLoginOnlyOnceConfirmed_AndThenEndsSessions()
    {
        var user = await TestUser.CreateAsync(fixture.Api);
        var address = NewAddress();

        using var changed = await PutEmailAsync(user, address, user.Password);
        using var beforeConfirmation = await LoginAsync(user.Email, user.Password);
        beforeConfirmation.StatusCode.ShouldBe(HttpStatusCode.OK);

        var token = await Accounts.LinkTokenAsync(fixture.Api.Services, address, AccountTokenPurpose.EmailChange);
        using var client = fixture.Api.CreateApiClient();
        using var confirmed = await client.PostAsJsonAsync("/api/auth/confirm-email", new { token, password = user.Password });
        confirmed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        using var oldToken = await user.Client.GetAsync(new Uri("/api/settings", UriKind.Relative));
        using var oldAddress = await LoginAsync(user.Email, user.Password);
        using var newAddress = await LoginAsync(address, user.Password);

        changed.StatusCode.ShouldBe(HttpStatusCode.OK);
        oldToken.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        oldAddress.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        newAddress.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    private static string NewAddress() => $"it-{Guid.NewGuid():N}@example.test";

    private static async Task<string?> TitleAsync(HttpResponseMessage response) =>
        (await response.ReadJsonAsync()).GetProperty("title").GetString();

    private async Task<HttpResponseMessage> LoginAsync(string email, string password)
    {
        using var client = fixture.Api.CreateApiClient();
        return await client.PostAsJsonAsync("/api/auth/login", new { email, password });
    }

    private async Task<HttpResponseMessage> RegisterAsync(string email, string displayName, string password)
    {
        using var client = fixture.Api.CreateApiClient();
        return await client.PostAsJsonAsync("/api/auth/register", new { email, displayName, password, healthConsentVersion = HealthDataConsentPolicy.CurrentVersion });
    }

    private async Task<HttpResponseMessage> RefreshAsync(string cookie)
    {
        using var client = fixture.Api.CreateApiClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        request.Headers.Add("X-BP-CSRF", "1");
        if (cookie.Length > 0)
        {
            request.Headers.Add("Cookie", cookie);
        }

        return await client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> PutEmailAsync(TestUser user, string email, string? currentPassword) =>
        user.Client.PutAsJsonAsync("/api/settings", new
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
            email,
            currentPassword,
        });
}
