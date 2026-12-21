using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace BpBastion.IntegrationTests.Support;

/// <summary>A real account: registered and logged in through the public endpoints.</summary>
internal sealed record TestUser(Guid Id, string Email, string Password, HttpClient Client, string RefreshCookie, string AccessToken)
{
    public const string TestPassword = "correct-horse-battery-staple";

    public static async Task<TestUser> CreateAsync(ApiFactory api)
    {
        var client = api.CreateApiClient();
        var email = $"it-{Guid.NewGuid():N}@example.test";

        using var registered = await client.PostAsJsonAsync("/api/auth/register", new { email, displayName = "Integration", password = TestPassword });
        registered.StatusCode.ShouldBe(HttpStatusCode.Accepted);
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
