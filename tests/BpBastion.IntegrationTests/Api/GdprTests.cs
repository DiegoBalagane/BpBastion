using System.Net;
using System.Net.Http.Json;
using BpBastion.Application.Reports;
using BpBastion.Domain.Common;
using BpBastion.Infrastructure.Persistence;
using BpBastion.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace BpBastion.IntegrationTests.Api;

/// <summary>US-8: the export holds the user's data; account deletion leaves no row and no file behind.</summary>
[Collection(BpSuite.Name)]
public sealed class GdprTests(BpFixture fixture)
{
    private const string Date = "2025-06-09";

    [Fact]
    public async Task Export_ContainsEveryKindOfDataTheUserHas()
    {
        var user = await CreateUserWithDataAsync();

        var export = await user.Client.GetJsonAsync("/api/me/export");

        export.GetProperty("profile").GetProperty("email").GetString().ShouldBe(user.Email);
        export.GetProperty("settings").GetProperty("thresholds").GetProperty("criticalSystolicFrom").GetInt32().ShouldBe(180);
        export.GetProperty("readings").EnumerateArray().Select(r => r.GetProperty("note").GetString()).ShouldBe(["kept"]);
        export.GetProperty("readingRevisions").EnumerateArray().Select(r => r.GetProperty("operation").GetString())
            .ShouldBe(["corrected", "removed"], ignoreOrder: true);
        export.GetProperty("alerts").GetArrayLength().ShouldBeGreaterThan(0);
        export.GetProperty("reports").GetArrayLength().ShouldBe(1);
        export.GetProperty("reminders").GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task DeleteAccount_WithAWrongPassword_DeletesNothing()
    {
        var user = await CreateUserWithDataAsync();

        using var response = await DeleteAsync(user, "not-the-password-123");

        await response.ShouldBeProblemAsync(HttpStatusCode.Unauthorized, "auth.invalid_credentials");
        (await user.Client.GetJsonAsync("/api/me/export")).GetProperty("readings").GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task DeleteAccount_LeavesZeroRowsInEveryPerUserTable_AndNoFiles()
    {
        var user = await CreateUserWithDataAsync();
        var bystander = await CreateUserWithDataAsync();
        // Discovered from the schema: a new per-user table fails here until the data set-up and the eraser cover it.
        var tables = await fixture.QueryAsync<string>(
            """
            SELECT QUOTENAME(c.TABLE_SCHEMA) + '.' + QUOTENAME(c.TABLE_NAME)
            FROM INFORMATION_SCHEMA.COLUMNS AS c
            JOIN INFORMATION_SCHEMA.TABLES AS t ON t.TABLE_SCHEMA = c.TABLE_SCHEMA AND t.TABLE_NAME = c.TABLE_NAME
            WHERE c.COLUMN_NAME = 'UserId' AND t.TABLE_TYPE = 'BASE TABLE'
            """);
        var before = await CountAsync(tables, user.Id);
        var sessionIds = await fixture.QueryAsync<Guid>(
            "SELECT s.Id FROM bp.Session s JOIN bp.MeasurementDay d ON d.Id = s.DayId WHERE d.UserId = @Id", new { user.Id });
        var bystanderBefore = await CountAsync(tables, bystander.Id);
        var folder = Path.Combine(fixture.Api.StorageRoot, user.Id.ToString("N"));
        Directory.Exists(folder).ShouldBeTrue();

        using var response = await DeleteAsync(user, user.Password);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        before.Where(t => t.Value == 0).Select(t => t.Key).ShouldBeEmpty("every per-user table must hold data before the delete");
        sessionIds.ShouldNotBeEmpty();
        (await CountAsync(tables, user.Id)).Where(t => t.Value != 0).ShouldBeEmpty();
        (await fixture.ScalarAsync<int>("SELECT COUNT(*) FROM auth.[User] WHERE Id = @Id", new { user.Id })).ShouldBe(0);
        (await fixture.ScalarAsync<int>("SELECT COUNT(*) FROM bp.Session WHERE Id IN @sessionIds", new { sessionIds })).ShouldBe(0);
        (await fixture.ScalarAsync<int>("SELECT COUNT(*) FROM bp.Reading WHERE SessionId IN @sessionIds", new { sessionIds })).ShouldBe(0);
        (await OutboxRowsAsync(user.Id)).ShouldBe(0);
        Directory.Exists(folder).ShouldBeFalse();
        (await CountAsync(tables, bystander.Id)).ShouldBe(bystanderBefore);
        (await OutboxRowsAsync(bystander.Id)).ShouldBeGreaterThan(0);
        using var afterDelete = await user.Client.GetAsync(new Uri("/api/settings", UriKind.Relative));
        afterDelete.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    private static Task<HttpResponseMessage> DeleteAsync(TestUser user, string password)
    {
        var request = new HttpRequestMessage(HttpMethod.Delete, "/api/me") { Content = JsonContent.Create(new { password }) };
        return user.Client.SendAsync(request);
    }

    private Task<int> OutboxRowsAsync(Guid user) =>
        fixture.ScalarAsync<int>("SELECT COUNT(*) FROM bp.OutboxMessage WHERE Body LIKE @pattern", new { pattern = $"%{user:D}%" });

    private async Task<Dictionary<string, int>> CountAsync(IEnumerable<string> tables, Guid user)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var table in tables)
        {
            counts[table] = await fixture.ScalarAsync<int>($"SELECT COUNT(*) FROM {table} WHERE UserId = @user", new { user });
        }

        return counts;
    }

    private async Task<TestUser> CreateUserWithDataAsync()
    {
        var user = await TestUser.CreateAsync(fixture.Api);
        await PutSettingsAsync(user);

        // One kept reading that raises a critical alert, one corrected and then removed (two revisions).
        await user.Client.RecordAsync(Http.Reading(Date, systolic: 185, diastolic: 112, note: "kept"));
        var other = await user.Client.RecordAsync(Http.Reading(Date, slot: "evening"));
        using (var corrected = await user.Client.PutAsJsonAsync($"/api/readings/{other}", new { systolic = 121, diastolic = 77 }))
        {
            corrected.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        using (var removed = await user.Client.DeleteAsync(new Uri($"/api/readings/{other}", UriKind.Relative)))
        {
            removed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        var reportId = Guid.NewGuid();
        using (var report = await user.Client.PostAsJsonAsync("/api/reports", new { from = "2025-06-01", to = "2025-06-30", reportId }))
        {
            report.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        }

        await fixture.Api.Services.GetRequiredService<IReportStorage>()
            .SaveAsync(new UserId(user.Id), reportId, ReportArtifact.Pdf, "%PDF"u8.ToArray(), CancellationToken.None);

        // Rows the public API cannot create (Worker reminders, the operator audit and Identity side tables).
        await fixture.ExecuteAsync(
            """
            INSERT INTO bp.ReminderSent (Id, UserId, LocalDate, Slot, DueAtUtc, CreatedAtUtc) VALUES (NEWID(), @Id, '2025-06-08', 1, '2025-06-08', '2025-06-08');
            INSERT INTO auth.AdminAudit (Id, UserId, Action, Operator, AtUtc) VALUES (NEWID(), @Id, 'test', 'test', '2025-06-08');
            INSERT INTO auth.UserRole (UserId, RoleId) VALUES (@Id, @Role);
            INSERT INTO auth.UserClaim (UserId, ClaimType, ClaimValue) VALUES (@Id, 'test', 'test');
            INSERT INTO auth.UserLogin (LoginProvider, ProviderKey, UserId) VALUES ('test', @Key, @Id);
            INSERT INTO auth.UserToken (UserId, LoginProvider, Name, Value) VALUES (@Id, 'test', 'test', 'test');
            """,
            new { user.Id, Role = BpDbContext.AdminRoleId, Key = user.Id.ToString() });
        return user;
    }

    private static async Task PutSettingsAsync(TestUser user)
    {
        using var response = await user.Client.PutAsJsonAsync("/api/settings", new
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
            email = user.Email,
        });
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }
}
