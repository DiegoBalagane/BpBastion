using System.Net;
using System.Net.Http.Json;
using BpBastion.Application.Analysis;
using BpBastion.Domain.Analysis;
using BpBastion.Domain.Common;
using BpBastion.IntegrationTests.Support;
using BpBastion.TestSupport;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace BpBastion.IntegrationTests.Persistence;

/// <summary>
/// Two writers of the same key, made deterministic: a competing transaction writes the row and stays open, the code
/// under test passes its "does it exist" check (the database uses row versioning) and then waits on that row,
/// and only then does the competitor commit.
/// </summary>
[Collection(BpSuite.Name)]
public sealed class RaceTests(BpFixture fixture)
{
    private static readonly DateOnly Day = new(2025, 3, 10);
    private static readonly DateTimeOffset At = new(2025, 3, 10, 7, 0, 0, TimeSpan.Zero);
    private readonly FakeClock _clock = new(At);

    [Fact]
    public async Task AlertStoredByAConcurrentAnalysis_IsSkipped_AndOnlyTheStoredOnesArePublished()
    {
        var user = new UserId(Guid.NewGuid());
        var duplicate = Raise(user, Day);
        var fresh = Raise(user, Day.AddDays(1));

        var stored = await RunAgainstAsync(
            """
            INSERT INTO bp.Alert (Id, UserId, DetectorId, Type, Severity, Status, WindowFrom, WindowTo, OccurredAtUtc, CreatedAtUtc, Explanation, Evidence, DedupKey)
            VALUES (NEWID(), @User, 'critical-threshold', 1, 3, 1, @Day, @Day, @Day, @Day, 'winner', '{}', @DedupKey)
            """,
            new { User = user.Value, Day, duplicate.DedupKey },
            async () =>
            {
                await using var scope = fixture.Api.Services.CreateAsyncScope();
                return await scope.ServiceProvider.GetRequiredService<IAlertRepository>().AddNewAsync([duplicate, fresh], CancellationToken.None);
            });

        stored.ShouldBe(1);
        (await fixture.QueryAsync<string>("SELECT Explanation FROM bp.Alert WHERE UserId = @User ORDER BY WindowTo", new { User = user.Value }))
            .ShouldBe(["winner", "explanation"]);
        (await OutboxRowsAsync(duplicate.Id.Value)).ShouldBe(0, "no message for an alert that was not stored");
        (await OutboxRowsAsync(fresh.Id.Value)).ShouldBe(1);
    }

    [Theory]
    [InlineData(true, HttpStatusCode.Accepted)]
    [InlineData(false, HttpStatusCode.Conflict)]
    public async Task ReportIdInsertedByAConcurrentRequest_IsARepeatForItsOwner_AndAConflictForAnyoneElse(bool sameUser, HttpStatusCode expected)
    {
        var user = await TestUser.CreateAsync(fixture.Api);
        var reportId = Guid.NewGuid();
        var from = Day.AddDays(-6);

        using var response = await RunAgainstAsync(
            """
            INSERT INTO bp.ReportSagaState (CorrelationId, CurrentState, UserId, RangeFrom, RangeTo, RequestedAtUtc, UpdatedAtUtc)
            VALUES (@reportId, 'Initial', @owner, @from, @Day, @Day, @Day)
            """,
            new { reportId, owner = sameUser ? user.Id : Guid.NewGuid(), from, Day },
            () => user.Client.PostAsJsonAsync("/api/reports", new { from, to = Day, reportId }));

        response.StatusCode.ShouldBe(expected);
        (await OutboxRowsAsync(reportId)).ShouldBe(0, "the losing request must not start a second generation");
    }

    [Fact]
    public async Task TheSameRefreshTokenUsedByTwoRequestsAtOnce_IsHonouredOnce()
    {
        var user = await TestUser.CreateAsync(fixture.Api);

        // The row lock changes nothing; it holds the first request at its update while the second waits for the session lock.
        var statuses = await RunAgainstAsync(
            "UPDATE auth.RefreshToken SET UsedAtUtc = UsedAtUtc WHERE UserId = @Id",
            new { user.Id },
            () => Task.WhenAll(RefreshAsync(user.RefreshCookie), RefreshAsync(user.RefreshCookie)),
            waiters: 2);

        statuses.Order().ShouldBe([HttpStatusCode.OK, HttpStatusCode.Unauthorized]);
    }

    private async Task<HttpStatusCode> RefreshAsync(string cookie)
    {
        using var client = fixture.Api.CreateApiClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        request.Headers.Add("X-BP-CSRF", "1");
        request.Headers.Add("Cookie", cookie);
        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }

    private Alert Raise(UserId user, DateOnly day) => Alert.Raise(
        user,
        new Anomaly(
            new DetectorId("critical-threshold"),
            AnomalyType.CriticalReading,
            AnomalySeverity.Critical,
            At,
            new DataWindow(day, day),
            "explanation",
            new Dictionary<string, decimal>()),
        _clock);

    private Task<int> OutboxRowsAsync(Guid id) =>
        fixture.ScalarAsync<int>("SELECT COUNT(*) FROM bp.OutboxMessage WHERE Body LIKE @pattern", new { pattern = $"%{id:D}%" });

    private async Task<T> RunAgainstAsync<T>(string competingWrite, object parameters, Func<Task<T>> action, int waiters = 1)
    {
        await using var competitor = await fixture.OpenSqlAsync();
        await using var transaction = (SqlTransaction)await competitor.BeginTransactionAsync();
        await competitor.ExecuteAsync(competingWrite, parameters, transaction);

        var running = action();
        await UntilWaitingForLocksAsync(waiters, running);
        await transaction.CommitAsync();
        return await running;
    }

    private async Task UntilWaitingForLocksAsync(int waiters, Task running)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (await fixture.ScalarAsync<int>(
            "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE database_id = DB_ID() AND wait_type LIKE 'LCK%'") < waiters)
        {
            running.IsCompleted.ShouldBeFalse("the code under test finished without meeting the competing row");
            await Task.Delay(20, timeout.Token);
        }
    }
}
