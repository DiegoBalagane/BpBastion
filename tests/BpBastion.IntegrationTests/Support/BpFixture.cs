using System.Reflection;
using BpBastion.Infrastructure;
using Dapper;
using Microsoft.Data.SqlClient;
using Testcontainers.MsSql;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace BpBastion.IntegrationTests.Support;

[CollectionDefinition(Name)]
public sealed class BpSuite : ICollectionFixture<BpFixture>
{
    public const string Name = "bp";
}

/// <summary>
/// One SQL Server container and one migrated database for the whole run. Tests isolate themselves by user id, never
/// by container or database. The collection runs its tests one at a time.
/// </summary>
public sealed class BpFixture : IAsyncLifetime
{
    /// <summary>Days of history of the large user: five years, two sessions a day = 3,652 sessions (NFR-PERF).</summary>
    public const int LargeHistoryDays = 1826;

    private readonly MsSqlContainer _sql = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-CU28-GDR1-ubuntu-22.04").Build();
    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), "bpbastion-it-" + Guid.NewGuid().ToString("N"));
    private Task<TestUser>? _largeUser;
    private Task? _referenceData;

    public string ConnectionString { get; private set; } = string.Empty;

    internal ApiFactory Api { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await _sql.StartAsync();
        var builder = new SqlConnectionStringBuilder(_sql.GetConnectionString()) { InitialCatalog = "BpBastion" };
        // "localhost" can resolve to ::1 first and time out on Windows hosts (S02 progress log).
        builder.DataSource = builder.DataSource.Replace("localhost", "127.0.0.1", StringComparison.OrdinalIgnoreCase);
        ConnectionString = builder.ConnectionString;

        // The production startup path applies the real migrations, including the embedded T-SQL objects.
        using (var migrator = NewFactory(overrides: new Dictionary<string, string?> { ["Database:MigrateOnStartup"] = "true" }))
        {
            _ = migrator.Services;
        }

        Api = NewFactory();
    }

    public async Task DisposeAsync()
    {
        if (Api is not null)
        {
            await Api.DisposeAsync();
        }

        await _sql.DisposeAsync();
        if (Directory.Exists(_storageRoot))
        {
            Directory.Delete(_storageRoot, recursive: true);
        }
    }

    internal ApiFactory NewFactory(string environment = "Testing", IReadOnlyDictionary<string, string?>? overrides = null) =>
        new(ConnectionString, _storageRoot, environment, overrides);

    public async Task<SqlConnection> OpenSqlAsync()
    {
        var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync();
        return connection;
    }

    public async Task<int> ExecuteAsync(string sql, object? parameters = null)
    {
        await using var connection = await OpenSqlAsync();
        return await connection.ExecuteAsync(sql, parameters, commandTimeout: 180);
    }

    public async Task<T> ScalarAsync<T>(string sql, object? parameters = null)
    {
        await using var connection = await OpenSqlAsync();
        return (await connection.ExecuteScalarAsync<T>(sql, parameters))!;
    }

    public async Task<List<T>> QueryAsync<T>(string sql, object? parameters = null)
    {
        await using var connection = await OpenSqlAsync();
        return (await connection.QueryAsync<T>(sql, parameters)).ToList();
    }

    /// <summary>
    /// A registered user with five years of data, plus nine other users with the same volume so that the per-user
    /// predicates have to be selective (the shape of db/reference/perf). Loaded once, on first use. Read-only for tests.
    /// </summary>
    internal Task<TestUser> LargeHistoryUserAsync() => _largeUser ??= LoadLargeHistoryAsync();

    /// <summary>Loads db/reference/01_dataset.sql (fixed user ids) once.</summary>
    public Task ReferenceDataAsync() => _referenceData ??= ExecuteAsync(ReferenceScript("01_dataset.sql"));

    public static string ReferenceScript(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Reference." + name)
            ?? throw new InvalidOperationException($"Reference script '{name}' is not embedded.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private async Task<TestUser> LoadLargeHistoryAsync()
    {
        var user = await TestUser.CreateAsync(Api);
        await BulkData.InsertHistoryAsync(this, user.Id, LargeHistoryDays);
        for (var i = 0; i < 9; i++)
        {
            await BulkData.InsertHistoryAsync(this, Guid.NewGuid(), LargeHistoryDays);
        }

        await ExecuteAsync(
            "UPDATE STATISTICS bp.MeasurementDay WITH FULLSCAN; UPDATE STATISTICS bp.Session WITH FULLSCAN; "
            + "UPDATE STATISTICS bp.Reading WITH FULLSCAN; UPDATE STATISTICS bp.vw_SessionTotals WITH FULLSCAN;");
        return user;
    }
}
