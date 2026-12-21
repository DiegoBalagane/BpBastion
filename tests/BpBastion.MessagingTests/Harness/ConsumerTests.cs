using BpBastion.Application.Abstractions;
using BpBastion.Application.Analysis;
using BpBastion.Application.Notifications;
using BpBastion.Application.Reminders;
using BpBastion.Application.Reports;
using BpBastion.Contracts.Alerts;
using BpBastion.Contracts.Analysis;
using BpBastion.Contracts.Reminders;
using BpBastion.Contracts.Reports;
using BpBastion.Domain.Analysis;
using BpBastion.Domain.Common;
using BpBastion.Domain.Measurements;
using BpBastion.Domain.Settings;
using BpBastion.Infrastructure.Persistence;
using BpBastion.Infrastructure.Reports;
using BpBastion.MessagingTests.Support;
using BpBastion.Worker.Consumers;
using BpBastion.Worker.Consumers.Reports;
using MassTransit;
using MassTransit.Testing;
using AlertRaised = BpBastion.Contracts.Alerts.AlertRaised;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace BpBastion.MessagingTests.Harness;

[Collection(MessagingSuite.Name)]
public sealed class ConsumerTests(Containers containers)
{
    private readonly RecordingSender _sender = new();
    private readonly FakeAlertReader _alerts = new();
    private readonly UserId _user = new(Guid.NewGuid());
    private readonly Replies _replies = new();

    private Task<HarnessHost> StartNotificationsAsync() => HarnessHost.StartAsync(
        containers,
        x =>
        {
            x.AddConsumer<SendAlertNotificationConsumer, SendAlertNotificationConsumerDefinition>();
            x.AddConsumer<SendCriticalAlertNotificationConsumer, SendCriticalAlertNotificationConsumerDefinition>();
            x.AddConsumer<SendReminderConsumer, SendReminderConsumerDefinition>();
        },
        s =>
        {
            s.AddSingleton<INotificationSender>(_sender);
            s.AddSingleton<IAlertNotificationReader>(_alerts);
            s.AddSingleton<IReminderRecipientReader, FakeReminderReader>();
            s.AddScoped<SendAlertNotificationHandler>();
            s.AddScoped<SendReminderHandler>();
        });

    private static AlertRaised Routine(Guid id, UserId user) =>
        new(id, user.Value, "critical-threshold", "Warning", new DateOnly(2026, 6, 10), new DateOnly(2026, 6, 10), DateTimeOffset.UnixEpoch);

    private static CriticalAlertRaised Critical(Guid id, UserId user) =>
        new(id, user.Value, "critical-threshold", "Critical", new DateOnly(2026, 6, 10), new DateOnly(2026, 6, 10), DateTimeOffset.UnixEpoch);

    [Fact]
    public async Task AlertRaised_IsConsumedByTheRoutineConsumerOnly_AndSendsOneEmail()
    {
        await using var host = await StartNotificationsAsync();
        var alert = _alerts.Add(_user, AnomalySeverity.Warning);

        await host.Harness.Bus.Publish(Routine(alert.Value, _user), c => c.MessageId = alert.Value);

        (await host.Harness.GetConsumerHarness<SendAlertNotificationConsumer>().Consumed.Any<AlertRaised>()).ShouldBeTrue();
        _sender.Sent.ShouldHaveSingleItem().ToAddress.ShouldBe($"{_user.Value:N}@example.test");
        host.Harness.GetConsumerHarness<SendCriticalAlertNotificationConsumer>().Consumed.Select<CriticalAlertRaised>(new CancellationToken(true))
            .ShouldBeEmpty();
    }

    [Fact]
    public async Task CriticalAlertRaised_GoesToTheCriticalQueue_NotTheRoutineOne()
    {
        await using var host = await StartNotificationsAsync();
        var alert = _alerts.Add(_user, AnomalySeverity.Critical);

        await host.Harness.Bus.Publish(Critical(alert.Value, _user), c => c.MessageId = alert.Value);

        var consumer = host.Harness.GetConsumerHarness<SendCriticalAlertNotificationConsumer>();
        (await consumer.Consumed.Any<CriticalAlertRaised>()).ShouldBeTrue();
        var queue = consumer.Consumed.Select<CriticalAlertRaised>().First().Context.ReceiveContext.InputAddress;
        queue.AbsolutePath.ShouldEndWith("/alert-notifications-critical");
        _sender.Sent.Count.ShouldBe(1);
    }

    [Fact]
    public async Task SameAlertMessageTwice_SendsOneEmail()
    {
        await using var host = await StartNotificationsAsync();
        var alert = _alerts.Add(_user, AnomalySeverity.Warning);

        await host.Harness.Bus.Publish(Routine(alert.Value, _user), c => c.MessageId = alert.Value);
        await HarnessHost.UntilConsumedAsync(containers, alert.Value);
        await host.PublishDuplicateAsync(containers, Routine(alert.Value, _user), alert.Value);

        _sender.Attempts.ShouldBe(1);
    }

    [Fact]
    public async Task SameReminderTwice_SendsOneEmail()
    {
        await using var host = await StartNotificationsAsync();
        var id = Guid.NewGuid();
        var message = new SlotReminderDue(id, _user.Value, new DateOnly(2026, 6, 10), "Morning", DateTimeOffset.UnixEpoch);

        await host.Harness.Bus.Publish(message, c => c.MessageId = id);
        await HarnessHost.UntilConsumedAsync(containers, id);
        await host.PublishDuplicateAsync(containers, message, id);

        _sender.Attempts.ShouldBe(1);
        (await host.Harness.GetConsumerHarness<SendReminderConsumer>().Consumed.Any<SlotReminderDue>()).ShouldBeTrue();
    }

    [Fact]
    public async Task FailingSender_IsRetriedThenRedelivered_AndFaultIsPublished()
    {
        _sender.Failing = true;
        await using var host = await StartNotificationsAsync();
        var alert = _alerts.Add(_user, AnomalySeverity.Warning);

        await host.Harness.Bus.Publish(Routine(alert.Value, _user), c => c.MessageId = alert.Value);

        (await host.Harness.Published.Any<Fault<AlertRaised>>()).ShouldBeTrue();
        // One scheduled redelivery, each delivery with the configured immediate retries.
        _sender.Attempts.ShouldBe((1 + 1) * (1 + HarnessHost.ImmediateRetries));
        _sender.Sent.ShouldBeEmpty();
    }

    [Fact]
    public async Task UnknownSlot_FaultsWithoutSending()
    {
        await using var host = await StartNotificationsAsync();
        var id = Guid.NewGuid();

        await host.Harness.Bus.Publish(new SlotReminderDue(id, _user.Value, new DateOnly(2026, 6, 10), "Noon", DateTimeOffset.UnixEpoch), c => c.MessageId = id);

        (await host.Harness.Published.Any<Fault<SlotReminderDue>>()).ShouldBeTrue();
        _sender.Attempts.ShouldBe(0);
    }

    private Task<HarnessHost> StartReportStepsAsync(InMemoryReportStorage storage) => HarnessHost.StartAsync(
        containers,
        x =>
        {
            x.AddConsumer<ReplyRecorder>();
            x.AddConsumer<CollectReportDataConsumer, CollectReportDataConsumerDefinition>();
            x.AddConsumer<RenderReportPdfConsumer, RenderReportPdfConsumerDefinition>();
            x.AddConsumer<SendReportEmailConsumer, SendReportEmailConsumerDefinition>();
        },
        s =>
        {
            s.AddSingleton(new ReportOptions { StepRedeliveryIntervals = [TimeSpan.FromSeconds(1)] });
            s.AddSingleton(_replies);
            s.AddSingleton<INotificationSender>(_sender);
            s.AddSingleton<IReportRequests, FakeReports>();
            s.AddSingleton<IReportStorage>(storage);
            var data = new FakeReportData();
            s.AddSingleton<IReportDataReader>(data);
            s.AddSingleton<IReportRenderer>(data);
            s.AddSingleton<IReportRecipientReader>(data);
            s.AddScoped<CollectReportDataHandler>();
            s.AddScoped<RenderReportPdfHandler>();
            s.AddScoped<SendReportEmailHandler>();
        });

    [Fact]
    public async Task ReportStepConsumers_EachPublishTheirReply_AndTheEmailCarriesThePdf()
    {
        var storage = new InMemoryReportStorage();
        await using var host = await StartReportStepsAsync(storage);
        var report = Guid.NewGuid();

        await host.Harness.Bus.Publish(new CollectReportData(report, _user.Value, new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 31)));
        var dataKey = (await _replies.WaitAsync<ReportDataCollected>()).DataKey;

        await host.Harness.Bus.Publish(new RenderReportPdf(report, _user.Value, dataKey));
        var pdfKey = (await _replies.WaitAsync<ReportPdfRendered>()).PdfKey;

        await host.Harness.Bus.Publish(new SendReportEmail(report, _user.Value, pdfKey));
        (await _replies.WaitAsync<ReportEmailSent>()).ReportId.ShouldBe(report);

        var mail = _sender.Sent.ShouldHaveSingleItem();
        mail.Attachments.ShouldNotBeNull().ShouldHaveSingleItem().Content.ToArray().ShouldBe(FakeReportData.Pdf);
        storage.Count.ShouldBe(1, "the data snapshot is deleted once the PDF exists");
    }

    [Fact]
    public async Task ReportStep_Duplicate_SendsOneEmail()
    {
        var storage = new InMemoryReportStorage();
        await using var host = await StartReportStepsAsync(storage);
        var report = Guid.NewGuid();
        var key = await storage.SaveAsync(_user, report, ReportArtifact.Pdf, FakeReportData.Pdf, default);
        var messageId = Guid.NewGuid();

        await host.Harness.Bus.Publish(new SendReportEmail(report, _user.Value, key), c => c.MessageId = messageId);
        await HarnessHost.UntilConsumedAsync(containers, messageId);
        await host.PublishDuplicateAsync(containers, new SendReportEmail(report, _user.Value, key), messageId);

        _sender.Attempts.ShouldBe(1);
    }

    [Fact]
    public async Task ReportStep_MissingSnapshot_PublishesAFaultAndNoReply()
    {
        await using var host = await StartReportStepsAsync(new InMemoryReportStorage());

        await host.Harness.Bus.Publish(new RenderReportPdf(Guid.NewGuid(), _user.Value, "missing"));

        (await host.Harness.Published.Any<Fault<RenderReportPdf>>()).ShouldBeTrue();
        _replies.Of<ReportPdfRendered>().ShouldBeEmpty();
    }

    [Fact]
    public async Task RunMlAnalysis_StoresTheFindingOnce_AndPublishesAlertRaisedThroughTheOutbox()
    {
        var history = Substitute.For<IMeasurementHistory>();
        var day = new DateOnly(2026, 6, 10);
        var sessions = Enumerable.Range(0, 40)
            .Select(i => new SessionSnapshot(
                day.AddDays(i - 39), Slot.Morning,
                [BloodPressure.Create(i == 39 ? 175 : 120 + (i % 3), 80).Value], new DateTimeOffset(day.AddDays(i - 39).ToDateTime(new TimeOnly(7, 0)), TimeSpan.Zero)))
            .ToList();
        history.LoadAsync(default, default, default, default).ReturnsForAnyArgs(new HistoryWindow(sessions, ThresholdProfile.Default, false));
        var scorer = Substitute.For<IStreamScorer>();
        scorer.DetectSpikes(default!, default, default).ReturnsForAnyArgs(call => call.Arg<IReadOnlyList<double>>()
            .Select((v, i) => new StreamScore(v > 170, v, 0.0001)).ToList());

        await using var host = await HarnessHost.StartAsync(
            containers,
            x =>
            {
                x.AddConsumer<ReplyRecorder>();
                x.AddConsumer<RunMlAnalysisConsumer, RunMlAnalysisConsumerDefinition>();
            },
            s =>
            {
                s.AddSingleton(_replies);
                s.AddSingleton(new AnalysisOptions());
                s.AddSingleton(TimeProvider.System);
                s.AddScoped<IAlertRepository, AlertRepository>();
                s.AddScoped(sp => new AnalysisService(history, [new MlSpikeDetector(new MlDetectionOptions(), scorer)], 90, TimeProvider.System));
                s.AddScoped<RunAnalysisHandler>();
            });
        var first = new RunMlAnalysis(Guid.NewGuid(), _user.Value, day.AddDays(-6), day, AnalysisTriggers.OnDemand);
        var second = first with { RequestId = Guid.NewGuid() };

        await host.Harness.Bus.Publish(first, c => c.MessageId = first.RequestId);
        (await _replies.WaitAsync<AlertRaised>()).UserId.ShouldBe(_user.Value);
        await host.Harness.Bus.Publish(second, c => c.MessageId = second.RequestId);
        await HarnessHost.UntilConsumedAsync(containers, second.RequestId);

        (await containers.ScalarAsync<int>("SELECT COUNT(*) FROM bp.Alert WHERE UserId = @Value", new { _user.Value })).ShouldBe(1);
        _replies.Of<AlertRaised>().Count.ShouldBe(1);
    }
}
