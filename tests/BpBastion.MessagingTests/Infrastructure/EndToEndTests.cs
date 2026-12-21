using BpBastion.Application.Messaging;
using BpBastion.MessagingTests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace BpBastion.MessagingTests.Infrastructure;

/// <summary>Api outbox → RabbitMQ → Worker consumer → SMTP → Mailpit (spec 7, stage 6).</summary>
[Collection(MessagingSuite.Name)]
public sealed class EndToEndTests(Containers containers)
{
    private const string CriticalQueue = "alert-notifications-critical";

    private readonly HostSettings _settings = new(containers);
    private readonly LogCapture _logs = new();

    private Task WaitForMailAsync(string address, int count = 1) => Poll.UntilAsync(
        async () => (await containers.Mail.ToAsync(address)).Count >= count, $"{count} e-mail(s) to the test user");

    [Fact]
    public async Task CriticalReading_ReachesTheUsersMailbox()
    {
        await using var api = new ApiHost(_settings, _logs);
        await using var worker = await new WorkerHost(_settings, _logs).StartAsync();
        var user = await api.RegisterAsync();

        await user.RecordCriticalReadingAsync();
        await WaitForMailAsync(user.Email);

        (await containers.Mail.ToAsync(user.Email)).ShouldHaveSingleItem().Subject.ShouldContain("ALARM");
    }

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
        (await containers.Mail.ToAsync(user.Email)).ShouldBeEmpty();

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

        var attempts = send.Attempts.Where(a => a.To == user.Email).Select(a => a.At).ToList();
        var perDelivery = 1 + HostSettings.ImmediateRetries;
        attempts.Count.ShouldBe((1 + HostSettings.Redeliveries.Length) * perDelivery);
        for (var i = 0; i < HostSettings.Redeliveries.Length; i++)
        {
            var gap = attempts[(i + 1) * perDelivery] - attempts[((i + 1) * perDelivery) - 1];
            // A small allowance for timer resolution: Quartz may fire a few milliseconds early.
            gap.ShouldBeGreaterThan(HostSettings.Redeliveries[i] - TimeSpan.FromMilliseconds(100), $"redelivery {i + 1}");
        }

        (await containers.Mail.ToAsync(user.Email)).ShouldBeEmpty();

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
