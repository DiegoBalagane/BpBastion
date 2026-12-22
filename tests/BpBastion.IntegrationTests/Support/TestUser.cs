using BpBastion.Application.Privacy;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using BpBastion.Infrastructure.Identity;
using BpBastion.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BpBastion.IntegrationTests.Support;

/// <summary>A real account: registered and logged in through the public endpoints.</summary>
internal sealed record TestUser(Guid Id, string Email, string Password, HttpClient Client, string RefreshCookie, string AccessToken)
{
    public const string TestPassword = "correct-horse-battery-staple";

    public static async Task<TestUser> CreateAsync(ApiFactory api)
    {
        var client = api.CreateApiClient();
        var email = $"it-{Guid.NewGuid():N}@example.test";

        using var registered = await client.PostAsJsonAsync("/api/auth/register", new { email, displayName = "Integration", password = TestPassword, healthConsentVersion = HealthDataConsentPolicy.CurrentVersion });
        registered.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        await Accounts.ConfirmAsync(api.Services, email);
        using var login = await client.PostAsJsonAsync("/api/auth/login", new { email, password = TestPassword });
        login.StatusCode.ShouldBe(HttpStatusCode.OK);

        var token = (await login.ReadJsonAsync()).GetProperty("accessToken").GetString()!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return new TestUser(SubjectOf(token), email, TestPassword, client, Http.RefreshCookieOf(login), token);
    }

    private static Guid SubjectOf(string jwt)
    {
        var payload = jwt.Split('.')[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + ((4 - (payload.Length % 4)) % 4), '=');
        using var json = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
        return json.RootElement.GetProperty("sub").GetGuid();
    }
}

internal static class Http
{
    public static async Task<JsonElement> ReadJsonAsync(this HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(body);
        return document.RootElement.Clone();
    }

    public static async Task<JsonElement> GetJsonAsync(this HttpClient client, string url)
    {
        using var response = await client.GetAsync(new Uri(url, UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, url);
        return await response.ReadJsonAsync();
    }

    /// <summary>Asserts the RFC 9457 shape of ADR 0005: media type, status, stable code and the matching type URI.</summary>
    public static async Task ShouldBeProblemAsync(this HttpResponseMessage response, HttpStatusCode status, string code)
    {
        response.StatusCode.ShouldBe(status);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        var problem = await response.ReadJsonAsync();
        problem.GetProperty("status").GetInt32().ShouldBe((int)status);
        problem.GetProperty("code").GetString().ShouldBe(code);
        problem.GetProperty("type").GetString().ShouldBe("urn:bpbastion:error:" + code);
        problem.GetProperty("title").GetString().ShouldNotBeNullOrWhiteSpace();
    }

    public static string RefreshCookieOf(HttpResponseMessage response) =>
        response.Headers.GetValues("Set-Cookie")
            .Single(c => c.StartsWith("bp_refresh=", StringComparison.Ordinal))
            .Split(';')[0];

    public static object Reading(string date, string slot = "morning", int systolic = 124, int diastolic = 79, int? pulse = 66, string? note = null) =>
        new { date, slot, systolic, diastolic, pulse, note };

    /// <summary>Records a reading and returns its id.</summary>
    public static async Task<Guid> RecordAsync(this HttpClient client, object reading)
    {
        using var response = await client.PostAsJsonAsync("/api/readings", reading);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.ReadJsonAsync()).GetProperty("readingId").GetGuid();
    }
}

/// <summary>Shortcuts for the parts of the account flows that need the Worker or an authenticator app.</summary>
internal static class Accounts
{
    /// <summary>Marks the address confirmed, as if the e-mailed link had been used.</summary>
    public static async Task ConfirmAsync(IServiceProvider services, string email)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BpDbContext>();
        await db.Users.Where(u => u.Email == email).ExecuteUpdateAsync(s => s.SetProperty(u => u.EmailConfirmed, true));
    }

    /// <summary>What the Worker does when it sends the newest pending e-mail: returns the token of its link.</summary>
    public static async Task<string> LinkTokenAsync(IServiceProvider services, string email, AccountTokenPurpose purpose)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BpDbContext>();
        var request = await (
            from token in db.AccountTokens
            join user in db.Users on token.UserId equals user.Id
            where token.Purpose == purpose && token.UsedAtUtc == null
                && (token.NewEmail == email || (token.NewEmail == null && user.Email == email))
            orderby token.CreatedAtUtc descending
            select token).FirstAsync();
        var raw = SecretCodes.NewToken();
        request.TokenHash = SecretCodes.Hash(raw);
        await db.SaveChangesAsync();
        return raw;
    }

    /// <summary>
    /// Admin role plus a session that counts as having passed the second factor; returns a client with a token that
    /// carries both.
    /// </summary>
    public static async Task<HttpClient> SignInAsAdminAsync(BpFixture fixture, ApiFactory api, TestUser user)
    {
        await fixture.ExecuteAsync(
            """
            INSERT INTO auth.UserRole (UserId, RoleId) VALUES (@Id, @Role);
            UPDATE auth.[User] SET TwoFactorEnabled = 1 WHERE Id = @Id;
            UPDATE auth.RefreshToken SET MfaVerified = 1 WHERE UserId = @Id;
            """,
            new { user.Id, Role = BpDbContext.AdminRoleId });

        var client = api.CreateApiClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        request.Headers.Add("X-BP-CSRF", "1");
        request.Headers.Add("Cookie", user.RefreshCookie);
        using var response = await client.SendAsync(request);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var token = (await response.ReadJsonAsync()).GetProperty("accessToken").GetString()!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }
}
