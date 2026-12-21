using BpBastion.IntegrationTests.Support;
using Dapper;

namespace BpBastion.IntegrationTests.Sql;

/// <summary>
/// The S04a views and functions against db/reference: a fixed dataset (gaps, a three-reading session, missing pulses,
/// another user) and expected values computed in JavaScript, independently of the T-SQL (db/reference/generate.mjs).
/// </summary>
[Collection(BpSuite.Name)]
public sealed class ReferenceObjectTests(BpFixture fixture)
{
    [Theory]
    [InlineData("bp.vw_SessionAverage", 18)]
    [InlineData("bp.vw_DailyStats", 10)]
    [InlineData("bp.vw_Rolling", 10)] // ten days with data: the frame of seven rows slides over gaps
    [InlineData("bp.fn_ProtocolWindow", 5)] // first day with data excluded, empty first day, empty window
    [InlineData("bp.fn_VariabilityIndices", 3)] // ten days, six days (BR-8 passes), five days (BR-8 rejects)
    [InlineData("bp.fn_Percentiles", 3)]
    public async Task Object_OnReferenceDataset_MatchesIndependentlyComputedValues(string objectName, int cases)
    {
        await fixture.ReferenceDataAsync();
        await using var connection = await fixture.OpenSqlAsync();
        await connection.ExecuteAsync(BpFixture.ReferenceScript("02_expected.sql"));

        // The script returns one row per object and then THROWs if any failed; the rows are read before the throw.
        await using var reader = await connection.ExecuteReaderAsync(BpFixture.ReferenceScript("03_compare.sql"));
        var results = new Dictionary<string, (int Cases, int Mismatches)>(StringComparer.Ordinal);
        while (await reader.ReadAsync())
        {
            results[reader.GetString(0)] = (reader.GetInt32(1), reader.GetInt32(2));
        }

        results[objectName].ShouldBe((cases, 0));
    }

    [Fact]
    public async Task ProtocolWindow_UsesTheUsersOwnThresholds()
    {
        var user = Guid.NewGuid();
        await BulkData.InsertHistoryAsync(fixture, user, days: 7, flat: true); // every reading 120/78
        const string Sql = "SELECT Classification FROM bp.fn_ProtocolWindow(@User, @From)";
        var parameters = new { User = user, From = BulkData.FirstDay(7).ToDateTime(TimeOnly.MinValue) };

        var withDefaults = await fixture.ScalarAsync<string>(Sql, parameters);
        await fixture.ExecuteAsync(
            """
            INSERT INTO bp.UserSettings (UserId, TimeZoneId, MorningSlotTime, EveningSlotTime, GraceMinutes, ReminderOptOut)
            VALUES (@User, 'Europe/Warsaw', '07:00', '20:00', 120, 0);
            INSERT INTO bp.ThresholdProfile (UserId, NormalSystolicBelow, NormalDiastolicBelow, ElevatedSystolicFrom,
                ElevatedDiastolicFrom, CriticalSystolicFrom, CriticalDiastolicFrom)
            VALUES (@User, 110, 70, 115, 75, 180, 110);
            """,
            parameters);
        var withOwn = await fixture.ScalarAsync<string>(Sql, parameters);

        withDefaults.ShouldBe("Normal");
        withOwn.ShouldBe("Elevated");
    }

    [Theory]
    [InlineData("bp.vw_SessionAverage", 14)]
    [InlineData("bp.vw_DailyStats", 7)]
    [InlineData("bp.vw_Rolling", 7)]
    public async Task View_FilteredByUser_ReturnsOnlyThatUsersRows(string view, int expectedRows)
    {
        var mine = Guid.NewGuid();
        await BulkData.InsertHistoryAsync(fixture, mine, days: 7);
        await BulkData.InsertHistoryAsync(fixture, Guid.NewGuid(), days: 7); // same dates, another user

        var rows = await fixture.ScalarAsync<int>($"SELECT COUNT(*) FROM {view} WHERE UserId = @User", new { User = mine });

        rows.ShouldBe(expectedRows);
    }
}
