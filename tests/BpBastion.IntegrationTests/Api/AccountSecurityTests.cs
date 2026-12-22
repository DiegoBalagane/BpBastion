using BpBastion.Application.Privacy;
using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using BpBastion.Infrastructure.Identity;
using BpBastion.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace BpBastion.IntegrationTests.Api;

/// <summary>E-mail confirmation, password reset, two-step verification and operator commands (ADR 0040).</summary>
[Collection(BpSuite.Name)]
public sealed class AccountSecurityTests(BpFixture fixture)
{
    private const string NewPassword = "another-long-passphrase-42";

    [Fact]
    public async Task ANewAccount_CannotSignIn_UntilItsLinkAndPasswordAreUsed()
    {
        var email = NewAddress();
        using (var registered = await PostAsync("/api/auth/register", new { email, displayName = "New", password = TestUser.TestPassword, healthConsentVersion = HealthDataConsentPolicy.CurrentVersion }))
        {
            registered.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        }

        using var early = await LoginAsync(email, TestUser.TestPassword);
        var token = await Accounts.LinkTokenAsync(fixture.Api.Services, email, AccountTokenPurpose.EmailConfirmation);
        using var wrongPassword = await PostAsync("/api/auth/confirm-email", new { token, password = NewPassword });
        using var confirmed = await PostAsync("/api/auth/confirm-email", new { token, password = TestUser.TestPassword });
        using var again = await PostAsync("/api/auth/confirm-email", new { token, password = TestUser.TestPassword });
        using var login = await LoginAsync(email, TestUser.TestPassword);

        await early.ShouldBeProblemAsync(HttpStatusCode.Unauthorized, "auth.invalid_credentials");
        await wrongPassword.ShouldBeProblemAsync(HttpStatusCode.Unauthorized, "auth.invalid_credentials");
        confirmed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        await again.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "account.invalid_token");
        login.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("/api/auth/forgot-password")]
    [InlineData("/api/auth/resend-confirmation")]
    public async Task AskingForAnEmail_AnswersTheSameForAnyAddress_AndIsCapped(string url)
    {
        var email = NewAddress();
        using (await PostAsync("/api/auth/register", new { email, displayName = "New", password = TestUser.TestPassword, healthConsentVersion = HealthDataConsentPolicy.CurrentVersion }))
        {
        }

        for (var i = 0; i < 8; i++)
        {
            using var known = await PostAsync(url, new { email });
            known.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        }

        using var unknown = await PostAsync(url, new { email = NewAddress() });
        unknown.StatusCode.ShouldBe(HttpStatusCode.Accepted);

        var queued = await fixture.ScalarAsync<int>(
            "SELECT COUNT(*) FROM auth.AccountToken t JOIN auth.[User] u ON u.Id = t.UserId WHERE u.Email = @email", new { email });
        queued.ShouldBeLessThanOrEqualTo(10); // 5 per hour and kind
    }

    [Fact]
    public async Task PasswordReset_EndsEverySession_AndTheLinkWorksOnce()
    {
        var user = await TestUser.CreateAsync(fixture.Api);
        using (await PostAsync("/api/auth/forgot-password", new { email = user.Email }))
        {
        }

        var token = await Accounts.LinkTokenAsync(fixture.Api.Services, user.Email, AccountTokenPurpose.PasswordReset);
        using var weak = await PostAsync("/api/auth/reset-password", new { token, password = "short" });
        using var reset = await PostAsync("/api/auth/reset-password", new { token, password = NewPassword });
        using var again = await PostAsync("/api/auth/reset-password", new { token, password = NewPassword });
        using var accessToken = await user.Client.GetAsync(new Uri("/api/settings", UriKind.Relative));
        using var refresh = await RefreshAsync(user.RefreshCookie);
        using var oldPassword = await LoginAsync(user.Email, user.Password);
        using var newPassword = await LoginAsync(user.Email, NewPassword);

        await weak.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "account.password_policy");
        reset.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        await again.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "account.invalid_token");
        accessToken.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        refresh.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        oldPassword.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        newPassword.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task TwoStepVerification_AsksForACode_AndARecoveryCodeWorksOnce()
    {
        var user = await TestUser.CreateAsync(fixture.Api);
        var (_, codes, _) = await EnableMfaAsync(user);

        using var withoutCode = await LoginAsync(user.Email, user.Password);
        using var wrongCode = await LoginAsync(user.Email, user.Password, "AAAAA-AAAAA");
        using var recovery = await LoginAsync(user.Email, user.Password, codes[0]);
        using var recoveryAgain = await LoginAsync(user.Email, user.Password, codes[0]);

        codes.Count.ShouldBe(10);
        await withoutCode.ShouldBeProblemAsync(HttpStatusCode.Unauthorized, "auth.mfa_required");
        await wrongCode.ShouldBeProblemAsync(HttpStatusCode.Unauthorized, "auth.invalid_mfa_code");
        recovery.StatusCode.ShouldBe(HttpStatusCode.OK);
        await recoveryAgain.ShouldBeProblemAsync(HttpStatusCode.Unauthorized, "auth.invalid_mfa_code");
    }

    [Fact]
    public async Task WrongCodes_LockTheAccount_EvenWithTheRightPassword()
    {
        var user = await TestUser.CreateAsync(fixture.Api);
        var (_, codes, _) = await EnableMfaAsync(user);
        for (var i = 0; i < 5; i++)
        {
            using var failed = await LoginAsync(user.Email, user.Password, "AAAAA-AAAAA");
        }

        using var locked = await LoginAsync(user.Email, user.Password, codes[0]);

        await locked.ShouldBeProblemAsync(HttpStatusCode.Unauthorized, "auth.invalid_credentials");
    }

    [Fact]
    public async Task TheAdminRole_IsIssuedOnlyAfterASecondFactor_AndItCannotBeTurnedOff()
    {
        var user = await TestUser.CreateAsync(fixture.Api);
        (await RunAdminAsync(AdminAccountCommands.Grant, user.Email)).ShouldBe(AdminCommandOutcome.Done);

        using var oldToken = await user.Client.GetAsync(new Uri("/api/settings", UriKind.Relative));
        using var withoutMfa = await SignInAsync(user.Email, user.Password);
        using var forbidden = await withoutMfa.PostAsync(new Uri("/api/admin/queues/reminders/replay?max=0", UriKind.Relative), null);
        var (client, _, key) = await EnableMfaAsync(user with { Client = withoutMfa });
        using var disable = await client.PostAsJsonAsync("/api/me/mfa/disable", new { password = user.Password, code = Totp(key) });

        oldToken.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        forbidden.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        await disable.ShouldBeProblemAsync(HttpStatusCode.Conflict, "account.mfa_required_for_admin");
        (await fixture.ScalarAsync<int>("SELECT COUNT(*) FROM auth.AdminAudit WHERE UserId = @Id", new { user.Id })).ShouldBe(1);
    }

    [Fact]
    public async Task AdminCommands_RefuseUnknownAndUnconfirmedAccounts()
    {
        var email = NewAddress();
        using (await PostAsync("/api/auth/register", new { email, displayName = "New", password = TestUser.TestPassword, healthConsentVersion = HealthDataConsentPolicy.CurrentVersion }))
        {
        }

        (await RunAdminAsync(AdminAccountCommands.Grant, NewAddress())).ShouldBe(AdminCommandOutcome.UnknownAccount);
        (await RunAdminAsync(AdminAccountCommands.Grant, email)).ShouldBe(AdminCommandOutcome.EmailNotConfirmed);
    }

    [Fact]
    public async Task ClosedRegistration_RejectsNewAccounts_AndSaysSoToTheUi()
    {
        using var api = fixture.NewFactory(overrides: new Dictionary<string, string?> { ["Registration:Enabled"] = "false" });
        using var client = api.CreateApiClient();

        using var register = await client.PostAsJsonAsync(
            "/api/auth/register", new { email = NewAddress(), displayName = "New", password = TestUser.TestPassword, healthConsentVersion = HealthDataConsentPolicy.CurrentVersion });
        var config = await client.GetJsonAsync("/api/auth/config");

        await register.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "auth.registration_disabled");
        config.GetProperty("registrationEnabled").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task DemoNotice_IsOffUnlessConfigured()
    {
        using var demo = fixture.NewFactory(overrides: new Dictionary<string, string?> { ["Hosting:DemoNotice"] = "true" });
        using var demoClient = demo.CreateApiClient();
        using var client = fixture.Api.CreateApiClient();

        var shown = await demoClient.GetJsonAsync("/api/auth/config");
        var hidden = await client.GetJsonAsync("/api/auth/config");

        shown.GetProperty("demoNotice").GetBoolean().ShouldBeTrue();
        hidden.GetProperty("demoNotice").GetBoolean().ShouldBeFalse();
    }

    /// <summary>Runs setup and enable like the settings screen; returns a client whose token carries the factor.</summary>
    private async Task<(HttpClient Client, List<string> RecoveryCodes, string Key)> EnableMfaAsync(TestUser user)
    {
        var client = user.Client;
        var cookieSource = await client.PostAsJsonAsync("/api/me/mfa/setup", new { password = user.Password });
        cookieSource.StatusCode.ShouldBe(HttpStatusCode.OK);
        var key = (await cookieSource.ReadJsonAsync()).GetProperty("sharedKey").GetString()!;
        cookieSource.Dispose();

        // Setup replaced the security stamp: sign in again, as the web client does through its refresh cookie.
        var fresh = await SignInAsync(user.Email, user.Password);
        using var enabled = await fresh.PostAsJsonAsync("/api/me/mfa/enable", new { code = Totp(key) });
        enabled.StatusCode.ShouldBe(HttpStatusCode.OK, await enabled.Content.ReadAsStringAsync());
        var codes = (await enabled.ReadJsonAsync()).GetProperty("recoveryCodes").EnumerateArray().Select(c => c.GetString()!).ToList();

        return (await SignInAsync(user.Email, user.Password, Totp(key)), codes, key);
    }

    /// <summary>RFC 6238 with the parameters authenticator apps use (SHA-1, 30 s, 6 digits).</summary>
    private static string Totp(string base32)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bytes = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (var c in base32)
        {
            buffer = (buffer << 5) | alphabet.IndexOf(c, StringComparison.Ordinal);
            bits += 5;
            if (bits >= 8)
            {
                bits -= 8;
                bytes.Add((byte)(buffer >> bits));
            }
        }

        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30);
#pragma warning disable CA5350 // TOTP is defined over HMAC-SHA1.
        var hash = HMACSHA1.HashData(bytes.ToArray(), counter);
#pragma warning restore CA5350
        var offset = hash[^1] & 0x0F;
        var value = BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(offset, 4)) & 0x7FFFFFFF;
        return (value % 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
    }

    private async Task<AdminCommandOutcome> RunAdminAsync(string action, string email)
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AdminAccountCommands>()
            .ExecuteAsync(action, email, "test", CancellationToken.None);
    }

    private static string NewAddress() => $"it-{Guid.NewGuid():N}@example.test";

    private async Task<HttpResponseMessage> PostAsync(string url, object body)
    {
        using var client = fixture.Api.CreateApiClient();
        return await client.PostAsJsonAsync(url, body);
    }

    private Task<HttpResponseMessage> LoginAsync(string email, string password, string? mfaCode = null) =>
        PostAsync("/api/auth/login", new { email, password, mfaCode });

    private async Task<HttpClient> SignInAsync(string email, string password, string? mfaCode = null)
    {
        using var login = await LoginAsync(email, password, mfaCode);
        login.StatusCode.ShouldBe(HttpStatusCode.OK, await login.Content.ReadAsStringAsync());
        var client = fixture.Api.CreateApiClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", (await login.ReadJsonAsync()).GetProperty("accessToken").GetString());
        return client;
    }

    private async Task<HttpResponseMessage> RefreshAsync(string cookie)
    {
        using var client = fixture.Api.CreateApiClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        request.Headers.Add("X-BP-CSRF", "1");
        request.Headers.Add("Cookie", cookie);
        return await client.SendAsync(request);
    }
}
