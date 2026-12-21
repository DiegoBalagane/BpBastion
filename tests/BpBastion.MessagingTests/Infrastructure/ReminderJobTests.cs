using BpBastion.Application.Reminders;
using BpBastion.Domain.Common;
using BpBastion.Domain.Measurements;
using BpBastion.MessagingTests.Support;
using BpBastion.TestSupport;
using BpBastion.Worker;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace BpBastion.MessagingTests.Infrastructure;

/// <summary>Spec 7 stage 8: restarting the Worker never duplicates a reminder.</summary>
[Collection(MessagingSuite.Name)]
public sealed class ReminderJobTests(Containers containers)
{
    private readonly HostSettings _settings = new(containers);
    private readonly LogCapture _logs = new();

    // Tomorrow 10:00 UTC: 11:00 or 12:00 in Warsaw, past the default morning deadline (09:00) of an account created
    // now, and more than the 12 h reminder window after any deadline of today.
    private static readonly DateTimeOffset Now = new(DateTime.UtcNow.Date.AddDays(1).AddHours(10), TimeSpan.Zero);

    private WorkerHost NewWorker() =>
        new(_settings, _logs, services: s => s.AddSingleton<TimeProvider>(new FakeClock(Now)));

    [Fact]
    public async Task ReminderJob_RunAgainAfterTwoRestarts_QueuesAndSendsOneReminder()
    {
        await using var api = new ApiHost(_settings, _logs);
        var user = await api.RegisterAsync();
        var userId = await containers.ScalarAsync<Guid>("SELECT Id FROM auth.[User] WHERE Email = @Email", new { user.Email });

        for (var start = 0; start < 3; start++)
        {
            await using var worker = await NewWorker().StartAsync();
            await worker.RunJobAsync(MissingSlotReminderJob.Key);
            await Poll.UntilAsync(async () => (await containers.Mail.ToAsync(user.Email)).Count >= 1, "the reminder e-mail");
            await Poll.UntilAsync(
                async () => await containers.ScalarAsync<int>("SELECT COUNT(*) FROM bp.OutboxMessage") == 0
                    && await containers.QueueDepthAsync("reminders") == 0,
                "nothing left to deliver");
        }

        (await containers.ScalarAsync<int>("SELECT COUNT(*) FROM bp.ReminderSent WHERE UserId = @userId", new { userId })).ShouldBe(1);
        (await containers.Mail.ToAsync(user.Email)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task Dispatch_WhenOneSlotWasAlreadyReminded_StoresNeitherRowsNorMessages()
    {
        await using var worker = await NewWorker().StartAsync();
        var userId = new UserId(Guid.NewGuid());
        var taken = new MissingSlot(userId, new DateOnly(2026, 6, 10), Slot.Morning, Now);
        var fresh = taken with { Slot = Slot.Evening };
        await containers.ExecuteAsync(
            """
            INSERT INTO bp.ReminderSent (Id, UserId, LocalDate, Slot, DueAtUtc, CreatedAtUtc)
            VALUES (NEWID(), @Value, '2026-06-10', 1, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET())
            """,
            new { userId.Value });

        await using var scope = worker.Services.CreateAsyncScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<IReminderDispatcher>();
        await Should.ThrowAsync<Microsoft.EntityFrameworkCore.DbUpdateException>(
            () => dispatcher.EnqueueAsync([fresh, taken], Now, default));

        (await containers.ScalarAsync<int>("SELECT COUNT(*) FROM bp.ReminderSent WHERE UserId = @Value", new { userId.Value })).ShouldBe(1);
        await using var connection = new SqlConnection(containers.ConnectionString);
        var messages = await connection.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM bp.OutboxMessage WHERE Body LIKE @pattern", new { pattern = $"%{userId.Value}%" });
        messages.ShouldBe(0);
    }
}
