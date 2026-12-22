using BpBastion.IntegrationTests.Support;
using BpBastion.Infrastructure.Persistence;
using BpBastion.Infrastructure.Retention;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace BpBastion.IntegrationTests.Persistence;

/// <summary>The retention queries against SQL Server (ADR 0038). Cutoffs lie far in the past to spare other tests' rows.</summary>
[Collection(BpSuite.Name)]
public sealed class RetentionStoreTests(BpFixture fixture)
{
    private static readonly DateTimeOffset Cutoff = new(2001, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task OnlyFinishedReportsBeforeTheCutoff_AreFoundAndDeleted()
    {
        var user = Guid.NewGuid();
        var completed = await InsertReportAsync(user, "Completed", Cutoff.AddDays(-2));
        var failed = await InsertReportAsync(user, "Failed", Cutoff.AddDays(-1));
        await InsertReportAsync(user, "Rendering", Cutoff.AddDays(-2));
        await InsertReportAsync(user, "Completed", Cutoff.AddDays(1));
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var store = new RetentionStore(scope.ServiceProvider.GetRequiredService<BpDbContext>());

        var expired = await store.FindExpiredReportsAsync(Cutoff, 100, CancellationToken.None);
        var deleted = await store.DeleteReportsAsync([.. expired.Select(e => e.ReportId)], CancellationToken.None);

        expired.Select(e => e.ReportId).ShouldBe([completed, failed]);
        deleted.ShouldBe(2);
        (await fixture.ScalarAsync<int>("SELECT COUNT(*) FROM bp.ReportSagaState WHERE UserId = @user", new { user })).ShouldBe(2);
    }

    [Fact]
    public async Task OnlyReminderKeysBeforeTheCutoff_AreDeleted()
    {
        var user = Guid.NewGuid();
        foreach (var created in new[] { Cutoff.AddDays(-1), Cutoff.AddDays(1) })
        {
            await using var connection = await fixture.OpenSqlAsync();
            await connection.ExecuteAsync(
                "INSERT INTO bp.ReminderSent (Id, UserId, LocalDate, Slot, DueAtUtc, CreatedAtUtc) VALUES (NEWID(), @user, @date, 1, @at, @at)",
                new { user, date = created.UtcDateTime.Date, at = created.UtcDateTime });
        }

        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var store = new RetentionStore(scope.ServiceProvider.GetRequiredService<BpDbContext>());

        var deleted = await store.DeleteRemindersSentBeforeAsync(Cutoff, CancellationToken.None);

        deleted.ShouldBe(1);
        (await fixture.ScalarAsync<int>("SELECT COUNT(*) FROM bp.ReminderSent WHERE UserId = @user", new { user })).ShouldBe(1);
    }

    private async Task<Guid> InsertReportAsync(Guid user, string state, DateTimeOffset updated)
    {
        var id = Guid.NewGuid();
        await using var connection = await fixture.OpenSqlAsync();
        await connection.ExecuteAsync(
            """
            INSERT INTO bp.ReportSagaState (CorrelationId, CurrentState, UserId, RangeFrom, RangeTo, RequestedAtUtc, UpdatedAtUtc)
            VALUES (@id, @state, @user, '2000-01-01', '2000-01-02', @at, @at)
            """,
            new { id, state, user, at = updated.UtcDateTime });
        return id;
    }
}
