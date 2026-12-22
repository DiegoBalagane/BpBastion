using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BpBastion.Application.Abstractions;
using BpBastion.Application.Statistics;
using BpBastion.Domain.Common;
using BpBastion.Infrastructure.Persistence;
using BpBastion.IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace BpBastion.IntegrationTests.Api;

/// <summary>What the caller sees when something behind the endpoint fails, and start-up with an unsafe configuration.</summary>
[Collection(BpSuite.Name)]
public sealed class FailureTests(BpFixture fixture)
{
    [Fact]
    public async Task UnexpectedException_Is500_WithoutAnythingFromTheException()
    {
        var response = await HistoryFailingWithAsync(new InvalidOperationException("reading 187/109 of ala@example.test"));

        await response.ShouldBeProblemAsync(HttpStatusCode.InternalServerError, "server.unexpected");
        var body = await response.Content.ReadAsStringAsync();
        body.ShouldNotContain("187");
        body.ShouldNotContain("ala@");
        body.ShouldNotContain(nameof(InvalidOperationException));
    }

    [Fact]
    public async Task ConcurrencyConflict_Is409_SoTheClientCanReload()
    {
        var response = await HistoryFailingWithAsync(new ConcurrencyConflictException("stale", new InvalidOperationException()));

        await response.ShouldBeProblemAsync(HttpStatusCode.Conflict, "concurrency.conflict");
    }

    [Theory]
    [InlineData("no-such-queue", 10, HttpStatusCode.BadRequest, "messaging.unknown_queue")]
    [InlineData("alert-notifications_error", 10, HttpStatusCode.BadRequest, "messaging.unknown_queue")]
    [InlineData("alert-notifications", 0, HttpStatusCode.BadRequest, "messaging.invalid_count")]
    [InlineData("alert-notifications", 501, HttpStatusCode.BadRequest, "messaging.invalid_count")]
    [InlineData("alert-notifications", 10, HttpStatusCode.ServiceUnavailable, "messaging.broker_unavailable")]
    public async Task Replay_ByAnAdmin_ReportsWhyNothingWasMoved(string queue, int max, HttpStatusCode status, string code)
    {
        // Nothing listens on port 1, so the last case meets an unreachable broker whatever runs on this machine.
        using var api = fixture.NewFactory(overrides: new Dictionary<string, string?>
        {
            ["Messaging:RabbitMq:Host"] = "127.0.0.1",
            ["Messaging:RabbitMq:Port"] = "1",
        });
        var user = await TestUser.CreateAsync(api);
        await fixture.ExecuteAsync(
            "INSERT INTO auth.UserRole (UserId, RoleId) VALUES (@Id, @Role)", new { user.Id, Role = BpDbContext.AdminRoleId });
        using var admin = await SignInAgainAsync(api, user);

        using var response = await admin.PostAsync(new Uri($"/api/admin/queues/{queue}/replay?max={max}", UriKind.Relative), null);

        await response.ShouldBeProblemAsync(status, code);
    }

    [Theory]
    [InlineData("Jwt:SigningKey", "")]
    [InlineData("Jwt:SigningKey", "31-bytes-is-one-byte-too-short!")]
    [InlineData("Jwt:SigningKey", "change-me-at-least-32-bytes-of-random-text")]
    [InlineData("Jwt:Issuer", "")]
    [InlineData("Jwt:AccessTokenMinutes", "61")]
    public void InProduction_AnUnsafeTokenConfiguration_StopsTheHost(string key, string value)
    {
        using var api = fixture.NewFactory("Production", new Dictionary<string, string?> { [key] = value });

        Should.Throw<InvalidOperationException>(() => api.Services).Message.ShouldContain(key);
    }

    private async Task<HttpResponseMessage> HistoryFailingWithAsync(Exception exception)
    {
        var user = await TestUser.CreateAsync(fixture.Api);
        await using var api = fixture.NewFactory();
        await using var failing = api.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddScoped<IHistoryQuery>(_ => new FailingHistory(exception))));
        using var client = failing.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", user.AccessToken);
        return await client.GetAsync(new Uri("/api/history?from=2025-06-01&to=2025-06-30", UriKind.Relative));
    }

    /// <summary>Roles are read when a token is issued, so a new role needs a new sign-in.</summary>
    private static async Task<HttpClient> SignInAgainAsync(ApiFactory api, TestUser user)
    {
        var client = api.CreateApiClient();
        using var login = await client.PostAsJsonAsync("/api/auth/login", new { email = user.Email, password = user.Password });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", (await login.ReadJsonAsync()).GetProperty("accessToken").GetString());
        return client;
    }

    private sealed class FailingHistory(Exception exception) : IHistoryQuery
    {
        public Task<HistoryView> GetAsync(UserId userId, DateOnly rangeStart, DateOnly rangeEnd, CancellationToken cancellationToken) =>
            Task.FromException<HistoryView>(exception);
    }
}
