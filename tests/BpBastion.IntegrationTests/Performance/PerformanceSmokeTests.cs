using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Json;
using BpBastion.IntegrationTests.Support;
using Xunit.Abstractions;

namespace BpBastion.IntegrationTests.Performance;

/// <summary>
/// NFR-PERF smoke: p95 over sequential requests for a user with five years of data, printed for the record. The
/// assertion is three times the target, so it catches an order-of-magnitude regression without being flaky on CI.
/// </summary>
[Collection(BpSuite.Name)]
public sealed class PerformanceSmokeTests(BpFixture fixture, ITestOutputHelper output)
{
    private const int Warmup = 5;
    private const int Samples = 40;

    [Theory]
    [InlineData("record", 200)]
    [InlineData("summary", 300)]
    [InlineData("variability", 300)]
    [InlineData("history", 300)]
    public async Task P95_StaysWithinThreeTimesTheTarget(string endpoint, int targetMilliseconds)
    {
        var user = await fixture.LargeHistoryUserAsync();
        var range = $"from={BulkData.FirstDay(BpFixture.LargeHistoryDays):yyyy-MM-dd}&to={BulkData.LastDay:yyyy-MM-dd}";
        var elapsed = new List<double>();

        for (var i = 0; i < Warmup + Samples; i++)
        {
            // Writes go to days after the history, one reading each.
            var date = BulkData.LastDay.AddDays(1 + i).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var started = Stopwatch.GetTimestamp();
            using var response = endpoint == "record"
                ? await user.Client.PostAsJsonAsync("/api/readings", Http.Reading(date))
                : await user.Client.GetAsync(new Uri(
                    endpoint == "history" ? $"/api/history?{range}" : $"/api/stats/{endpoint}?{range}", UriKind.Relative));
            var milliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

            response.IsSuccessStatusCode.ShouldBeTrue();
            if (i >= Warmup)
            {
                elapsed.Add(milliseconds);
            }
        }

        elapsed.Sort();
        var p95 = elapsed[(int)Math.Ceiling(0.95 * elapsed.Count) - 1];
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{endpoint}: p50 {elapsed[elapsed.Count / 2]:F1} ms, p95 {p95:F1} ms (target {targetMilliseconds} ms, n={elapsed.Count})"));
        p95.ShouldBeLessThan(3 * targetMilliseconds);
    }
}
