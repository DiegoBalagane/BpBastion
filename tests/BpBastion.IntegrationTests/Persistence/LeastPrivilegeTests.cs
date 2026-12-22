using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using BpBastion.IntegrationTests.Support;
using Dapper;
using Microsoft.Data.SqlClient;

namespace BpBastion.IntegrationTests.Persistence;

/// <summary>
/// The production database setup (ADR 0041): <c>deploy/sql/init.sql</c>, migrations as <c>bp_migrator</c>, the Api as
/// <c>bp_app</c>. Uses its own database on the shared server.
/// </summary>
[Collection(BpSuite.Name)]
public sealed partial class LeastPrivilegeTests(BpFixture fixture)
{
    private const string Database = "BpBastionLeastPrivilege";

    // Random per run; the suffix satisfies the SQL Server password policy.
    private static readonly string MigratorPassword = NewPassword();
    private static readonly string AppPassword = NewPassword();

    [Fact]
    public async Task AppLogin_ServesTheApi_ButCannotChangeTheSchema()
    {
        await PrepareAsync();
        using (var migrator = fixture.NewFactory(overrides: Settings("bp_migrator", MigratorPassword, migrate: true)))
        {
            _ = migrator.Services;
        }

        using var api = fixture.NewFactory(overrides: Settings("bp_app", AppPassword, migrate: false));
        var user = await TestUser.CreateAsync(api);
        var date = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1);

        using var recorded = await user.Client.PostAsJsonAsync(
            "/api/readings", new { date, slot = "morning", systolic = 120, diastolic = 80 });
        recorded.StatusCode.ShouldBe(HttpStatusCode.Created);
        // Functions and procedures need EXECUTE; the statistics read the indexed view.
        await user.Client.GetJsonAsync($"/api/stats/summary?from={date:yyyy-MM-dd}&to={date:yyyy-MM-dd}");

        await using var app = new SqlConnection(ConnectionString("bp_app", AppPassword));
        await Should.ThrowAsync<SqlException>(() => app.ExecuteAsync("CREATE TABLE bp.Forbidden (Id int);"));
        await Should.ThrowAsync<SqlException>(() => app.ExecuteAsync("DROP TABLE bp.Alert;"));
        await Should.ThrowAsync<SqlException>(() => app.ExecuteAsync("CREATE USER intruder WITHOUT LOGIN;"));
    }

    private static Dictionary<string, string?> Settings(string login, string password, bool migrate) => new()
    {
        ["ConnectionStrings:BpBastion"] = SharedServer + $";Database={Database};User Id={login};Password={password}",
        ["Database:MigrateOnStartup"] = migrate ? "true" : "false",
    };

    private static string SharedServer { get; set; } = string.Empty;

    private string ConnectionString(string login, string password) =>
        new SqlConnectionStringBuilder(fixture.ConnectionString) { InitialCatalog = Database, UserID = login, Password = password }
            .ConnectionString;

    private async Task PrepareAsync()
    {
        var shared = new SqlConnectionStringBuilder(fixture.ConnectionString);
        SharedServer = $"Server={shared.DataSource};TrustServerCertificate=True";

        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Deploy.init.sql")
            ?? throw new InvalidOperationException("init.sql is not embedded.");
        using var reader = new StreamReader(stream);
        var script = (await reader.ReadToEndAsync())
            .Replace("$(DB_NAME)", Database, StringComparison.Ordinal)
            .Replace("$(DB_MIGRATOR_PASSWORD)", MigratorPassword, StringComparison.Ordinal)
            .Replace("$(DB_APP_PASSWORD)", AppPassword, StringComparison.Ordinal);

        await using var connection = await fixture.OpenSqlAsync();
        foreach (var batch in BatchSeparator().Split(script).Where(b => !string.IsNullOrWhiteSpace(b)))
        {
            await connection.ExecuteAsync(batch);
        }
    }

    private static string NewPassword() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16)) + "a-Z9";

    [GeneratedRegex(@"^GO\s*$", RegexOptions.Multiline)]
    private static partial Regex BatchSeparator();
}
