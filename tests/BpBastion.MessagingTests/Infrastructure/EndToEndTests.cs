using BpBastion.Application.Messaging;
using BpBastion.Application.Privacy;
using BpBastion.Domain.Analysis;
using BpBastion.MessagingTests.Support;
using BpBastion.Worker;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace BpBastion.MessagingTests.Infrastructure;

/// <summary>Api outbox → RabbitMQ → Worker consumer → SMTP → Mailpit (spec 7, stage 6).</summary>
[Collection(MessagingSuite.Name)]
public sealed class EndToEndTests(Containers containers)
{
    private const string CriticalQueue = "alert-notifications-critical";

    private readonly HostSettings _settings = new(containers);
    private readonly LogCapture _logs = new();

    private Task WaitForMailAsync(string address, int count = 1) => Poll.UntilAsync(
        async () => (await containers.Mail.AlertsToAsync(address)).Count >= count, $"{count} e-mail(s) to the test user");

    [Fact]
    public async Task CriticalReading_ReachesTheUsersMailbox()
    {
        await using var api = new ApiHost(_settings, _logs);
        await using var worker = await new WorkerHost(_settings, _logs).StartAsync();
        var user = await api.RegisterAsync();

        await user.RecordCriticalReadingAsync();
        await WaitForMailAsync(user.Email);

        (await containers.Mail.AlertsToAsync(user.Email)).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task NightlyMlBatch_QueuesEligibleUsers_AndTheConsumerStoresTheirAlerts()
    {
        var scorer = Substitute.For<IStreamScorer>();
        scorer.DetectSpikes(default!, default, default).ReturnsForAnyArgs(
            call => call.Arg<IReadOnlyList<double>>().Select(v => new StreamScore(v > 170, v, 0.0001)).ToList());
        scorer.DetectChangePoints(default!, default, default).ReturnsForAnyArgs(
            call => call.Arg<IReadOnlyList<double>>().Select(v => new StreamScore(false, v, 1)).ToList());
        var userId = Guid.NewGuid();
        await InsertConsentedUserAsync(userId);
        await InsertDailyReadingsAsync(userId, days: 40, lastSystolic: 175);
        await using var worker = await new WorkerHost(_settings, _logs, services: s => s.AddSingleton(scorer)).StartAsync();

        await worker.RunJobAsync(MlAnalysisBatchJob.Key);

        await Poll.UntilAsync(
            async () => await containers.ScalarAsync<int>(
                "SELECT COUNT(*) FROM bp.Alert WHERE UserId = @userId AND DetectorId = 'mlnet-spike'", new { userId }) == 1,
            "the alert of the batch run");
    }

    /// <summary>An account with the current consent: without it the batch skips the user (ADR 0043).</summary>
    private Task<int> InsertConsentedUserAsync(Guid userId) => containers.ExecuteAsync(
        """
        INSERT INTO auth.[User] (Id, DisplayName, CreatedAtUtc, EmailConfirmed, PhoneNumberConfirmed, TwoFactorEnabled,
                                 LockoutEnabled, AccessFailedCount)
        VALUES (@userId, 'Batch', SYSUTCDATETIME(), 1, 0, 0, 0, 0);
        INSERT INTO auth.HealthDataConsent (Id, UserId, Version, GrantedAtUtc)
        VALUES (NEWID(), @userId, @version, SYSUTCDATETIME());
        """,
        new { userId, version = HealthDataConsentPolicy.CurrentVersion });

    /// <summary>One flat morning session a day up to today, the last one at <paramref name="lastSystolic"/>.</summary>
    private Task<int> InsertDailyReadingsAsync(Guid userId, int days, int lastSystolic) => containers.ExecuteAsync(
        """
        DECLARE @i int = 0;
        WHILE @i < @days
        BEGIN
            DECLARE @day uniqueidentifier = NEWID(), @session uniqueidentifier = NEWID();
            DECLARE @date date = DATEADD(day, -@i, CAST(SYSUTCDATETIME() AS date));
            INSERT INTO bp.MeasurementDay (Id, UserId, LocalDate) VALUES (@day, @userId, @date);
            INSERT INTO bp.Session (Id, DayId, Slot) VALUES (@session, @day, 1);
            INSERT INTO bp.Reading (Id, SessionId, UserId, Systolic, Diastolic, MeasuredAtUtc, Ordinal, IsBackfilled)
            VALUES (NEWID(), @session, @userId, CASE WHEN @i = 0 THEN @lastSystolic ELSE 120 END, 80,
                    CAST(@date AS datetime2(3)), 1, 0);
            SET @i += 1;
        END
        """,
        new { userId, days, lastSystolic });

    [Fact]
    public async Task ConsumerDown_MessageWaitsOnTheBroker_AndIsDeliveredWhenItReturns()
    {
        await using var api = new ApiHost(_settings, _logs);
        var user = await api.RegisterAsync();
        // A first run declares the durable queues and bindings, as any deployment has done once.
        await using (await new WorkerHost(_settings, _logs).StartAsync())
        {
        }

        await user.RecordCriticalReadingAsync();
        await Poll.UntilAsync(async () => await containers.QueueDepthAsync(CriticalQueue) == 1, "the message on the queue");
        (await containers.Mail.AlertsToAsync(user.Email)).ShouldBeEmpty();

        await using var worker = await new WorkerHost(_settings, _logs).StartAsync();
        await WaitForMailAsync(user.Email);
        await Poll.UntilAsync(async () => await containers.QueueDepthAsync(CriticalQueue) == 0, "the queue drained");
    }

    [Fact]
    public async Task FailingConsumer_RetriesWithTheConfiguredDelays_EndsInErrorQueue_AndReplayDelivers()
    {
        var send = new SendSwitch { Failing = true };
        await using var api = new ApiHost(_settings, _logs);
        await using var worker = await new WorkerHost(_settings, _logs, send).StartAsync();
        var user = await api.RegisterAsync();
        await containers.PurgeAsync(CriticalQueue + "_error");

        await user.RecordCriticalReadingAsync();
        await Poll.UntilAsync(async () => await containers.QueueDepthAsync(CriticalQueue + "_error") == 1, "the message in _error");

        var attempts = send.Attempts
            .Where(a => a.To == user.Email && a.Subject.Contains(Mail.AlertMarker, StringComparison.Ordinal))
           .Select(a => a.At).ToList();
        var perDelivery = 1 + HostSettings.ImmediateRetries;
        attempts.Count.ShouldBe((1 + HostSettings.Redeliveries.Length) * perDelivery);
        for (var i = 0; i < HostSettings.Redeliveries.Length; i++)
        {
            var gap = attempts[(i + 1) * perDelivery] - attempts[((i + 1) * perDelivery) - 1];
            // A small allowance for timer resolution: Quartz may fire a few milliseconds early.
            gap.ShouldBeGreaterThan(HostSettings.Redeliveries[i] - TimeSpan.FromMilliseconds(100), $"redelivery {i + 1}");
        }

        (await containers.Mail.AlertsToAsync(user.Email)).ShouldBeEmpty();

        send.Failing = false;
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var replay = await scope.ServiceProvider.GetRequiredService<IDeadLetterReplayer>()
                .ReplayAsync(CriticalQueue, 10, default);
            replay.IsSuccess.ShouldBeTrue();
            replay.Value.Moved.ShouldBe(1);
        }

        await WaitForMailAsync(user.Email);
        (await containers.QueueDepthAsync(CriticalQueue + "_error")).ShouldBe(0u);
    }
}
