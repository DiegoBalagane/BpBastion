using System.Net.Http.Json;
using System.Xml.Linq;
using BpBastion.IntegrationTests.Support;
using Xunit.Abstractions;

namespace BpBastion.IntegrationTests.Performance;

/// <summary>
/// NFR-PERF / ADR 0013: on a table holding 36k sessions, the queries the Api actually sends for a user with five years
/// of history reach the measurement tables by seeks only. The commands are captured from real requests and replayed
/// with their parameters under SET STATISTICS XML.
/// </summary>
[Collection(BpSuite.Name)]
public sealed class QueryPlanTests(BpFixture fixture, ITestOutputHelper output)
{
    private static readonly XNamespace Plan = "http://schemas.microsoft.com/sqlserver/2004/07/showplan";
    private static readonly string[] MeasurementObjects = ["[Reading]", "[Session]", "[MeasurementDay]", "[vw_SessionTotals]"];

    [Theory]
    [InlineData("history", "bp.vw_Rolling")]
    [InlineData("summary", "bp.fn_ProtocolWindow")]
    [InlineData("variability", "bp.fn_VariabilityIndices")]
    [InlineData("day", "[MeasurementDay]")]
    [InlineData("record", "bp.ThresholdProfile")] // includes the analysis window, read from the base tables
    public async Task UserFilteredQueries_NeverScanTheMeasurementTables(string endpoint, string marker)
    {
        var user = await fixture.LargeHistoryUserAsync();
        var sessions = await fixture.ScalarAsync<int>(
            "SELECT COUNT(*) FROM bp.vw_SessionTotals WITH (NOEXPAND) WHERE UserId = @Id", new { user.Id });
        sessions.ShouldBeGreaterThanOrEqualTo(3600);
        var range = $"from={BulkData.FirstDay(BpFixture.LargeHistoryDays):yyyy-MM-dd}&to={BulkData.LastDay:yyyy-MM-dd}";

        using var probe = new SqlCommandProbe();
        using var response = endpoint == "record"
            ? await user.Client.PostAsJsonAsync("/api/readings", Http.Reading($"{BulkData.LastDay.AddDays(90):yyyy-MM-dd}"))
            : await user.Client.GetAsync(new Uri(endpoint switch
            {
                "history" => $"/api/history?{range}",
                "summary" => $"/api/stats/summary?{range}",
                "variability" => $"/api/stats/variability?{range}",
                _ => $"/api/days/{BulkData.LastDay:yyyy-MM-dd}",
            }, UriKind.Relative));
        response.IsSuccessStatusCode.ShouldBeTrue();
        var commands = probe.Commands
            .Where(c => c.CommandText.TrimStart().StartsWith("SET NOCOUNT", StringComparison.Ordinal)
                || c.CommandText.Contains("SELECT", StringComparison.Ordinal))
            .Where(c => !c.CommandText.Contains("[auth]", StringComparison.Ordinal))
            .ToList();
        commands.ShouldContain(c => c.CommandText.Contains(marker, StringComparison.Ordinal), "the query under test was not captured");

        var accesses = new List<(string Operator, string Table, string Index)>();
        foreach (var command in commands.Where(c => !c.CommandText.Contains("INSERT", StringComparison.Ordinal)))
        {
            accesses.AddRange(await AccessPathsAsync(command));
        }

        foreach (var access in accesses.Distinct())
        {
            output.WriteLine($"{endpoint}: {access.Operator} {access.Table} {access.Index}");
        }

        accesses.ShouldContain(a => a.Operator.EndsWith("Seek", StringComparison.Ordinal) && MeasurementObjects.Contains(a.Table));
        accesses.Where(a => a.Operator.EndsWith("Scan", StringComparison.Ordinal) && MeasurementObjects.Contains(a.Table))
            .ShouldBeEmpty();
    }

    private async Task<List<(string Operator, string Table, string Index)>> AccessPathsAsync(Microsoft.Data.SqlClient.SqlCommand command)
    {
        await using var connection = await fixture.OpenSqlAsync();
        await using (var on = connection.CreateCommand())
        {
            on.CommandText = "SET STATISTICS XML ON";
            await on.ExecuteNonQueryAsync();
        }

        command.Connection = connection;
        command.Transaction = null;
        var accesses = new List<(string, string, string)>();
        await using var reader = await command.ExecuteReaderAsync();
        do
        {
            var isPlan = reader.FieldCount == 1 && reader.GetName(0).StartsWith("Microsoft SQL Server", StringComparison.Ordinal);
            while (await reader.ReadAsync())
            {
                if (!isPlan)
                {
                    continue;
                }

                var plan = XDocument.Parse(reader.GetString(0));
                foreach (var operation in plan.Descendants(Plan + "RelOp"))
                {
                    // The operator's own object: a direct child of its IndexScan / TableScan element.
                    var target = operation.Elements().Elements(Plan + "Object").FirstOrDefault();
                    if (target is not null)
                    {
                        accesses.Add((
                            (string)operation.Attribute("PhysicalOp")!,
                            (string?)target.Attribute("Table") ?? string.Empty,
                            (string?)target.Attribute("Index") ?? string.Empty));
                    }
                }
            }
        }
        while (await reader.NextResultAsync());

        return accesses;
    }
}
