using BpBastion.Application.Notifications;
using BpBastion.Application.Reminders;
using BpBastion.Application.Tests.Fakes;
using BpBastion.Domain.Analysis;
using BpBastion.Domain.Measurements;
using NSubstitute;

namespace BpBastion.Application.Tests.Notifications;

public class NotificationHandlersTests
{
    private static readonly DateOnly Day = new(2026, 12, 19);

    private readonly IAlertNotificationReader _alertReader = Substitute.For<IAlertNotificationReader>();
    private readonly INotificationSender _sender = Substitute.For<INotificationSender>();

    private static AlertNotificationData AlertData(
        AnomalySeverity severity = AnomalySeverity.Critical,
        AlertStatus status = AlertStatus.Open,
        string detector = "critical-threshold",
        string name = "Ala",
        string explanation = "Powód alertu") => new(
            new AlertId(Guid.NewGuid()),
            detector,
            severity,
            status,
            Day,
            Day,
            explanation,
            new Dictionary<string, decimal> { ["maxSystolic"] = 190m, ["maxDiastolic"] = 100.5m },
            "ala@example.test",
            name);

    private SendAlertNotificationHandler AlertHandler(AlertNotificationData? data)
    {
        _alertReader.GetAsync(default, default, default).ReturnsForAnyArgs(data);
        return new SendAlertNotificationHandler(_alertReader, _sender);
    }

    private EmailMessage Sent() => _sender.ReceivedCalls().Single().GetArguments()[0].ShouldBeOfType<EmailMessage>();

    // ---- Alert notification handler ----

    [Fact]
    public async Task Alert_Missing_IsSkippedWithoutSending()
    {
        var outcome = await AlertHandler(null).HandleAsync(new AlertId(Guid.NewGuid()), TestUsers.Owner, CancellationToken.None);

        outcome.ShouldBe(AlertNotificationOutcome.SkippedMissing);
        await _sender.DidNotReceiveWithAnyArgs().SendAsync(default!, default);
    }

    [Theory]
    [InlineData(AlertStatus.Acknowledged)]
    [InlineData(AlertStatus.Superseded)]
    public async Task Alert_NotOpenAnymore_IsSkippedWithoutSending(AlertStatus status)
    {
        var outcome = await AlertHandler(AlertData(status: status)).HandleAsync(new AlertId(Guid.NewGuid()), TestUsers.Owner, CancellationToken.None);

        outcome.ShouldBe(AlertNotificationOutcome.SkippedNotOpen);
        await _sender.DidNotReceiveWithAnyArgs().SendAsync(default!, default);
    }

    [Fact]
    public async Task Alert_Open_IsSentToTheOwner()
    {
        var outcome = await AlertHandler(AlertData()).HandleAsync(new AlertId(Guid.NewGuid()), TestUsers.Owner, CancellationToken.None);

        outcome.ShouldBe(AlertNotificationOutcome.Sent);
        Sent().ToAddress.ShouldBe("ala@example.test");
    }

    // ---- Alert e-mail template (BR-7, escaping) ----

    [Fact]
    public void AlertEmail_Critical_CarriesTheCallTheDoctorAnd112Advice_InBothBodies()
    {
        var message = AlertEmailTemplate.Render(AlertData(AnomalySeverity.Critical));

        message.Subject.ShouldContain("ALARM");
        message.TextBody.ShouldContain(AlertEmailTemplate.CriticalAdvice);
        message.HtmlBody.ShouldContain("112");
        message.TextBody.ShouldContain("190/100,5 mmHg"); // integer and decimal evidence, Polish decimal comma
    }

    [Theory]
    [InlineData(AnomalySeverity.Warning, "ostrzeżenie")]
    [InlineData(AnomalySeverity.Info, "informacja")]
    public void AlertEmail_NonCritical_HasNoEmergencyAdvice(AnomalySeverity severity, string subjectWord)
    {
        var message = AlertEmailTemplate.Render(AlertData(severity, detector: "jump-vs-baseline"));

        message.Subject.ShouldContain(subjectWord);
        message.TextBody.ShouldNotContain("112");
        message.HtmlBody.ShouldNotContain("112");
    }

    [Fact]
    public void AlertEmail_EveryMessageCarriesTheMedicalDisclaimer()
    {
        foreach (var severity in Enum.GetValues<AnomalySeverity>())
        {
            var message = AlertEmailTemplate.Render(AlertData(severity));

            message.TextBody.ShouldContain(AlertEmailTemplate.Disclaimer);
            message.HtmlBody.ShouldContain("nie jest wyrobem medycznym");
        }
    }

    [Fact]
    public void AlertEmail_UserControlledTextIsHtmlEncoded()
    {
        var message = AlertEmailTemplate.Render(AlertData(name: "<script>alert(1)</script>", explanation: "a < b & c"));

        message.HtmlBody.ShouldNotContain("<script>");
        message.HtmlBody.ShouldContain("&lt;script&gt;");
        message.HtmlBody.ShouldContain("a &lt; b &amp; c");
    }

    [Fact]
    public void AlertEmail_BlankName_UsesAGenericGreetingAndNoRecipientName()
    {
        var message = AlertEmailTemplate.Render(AlertData(name: "  "));

        message.ToName.ShouldBeNull();
        message.TextBody.ShouldContain("Dzień dobry,");
    }

    [Fact]
    public void AlertEmail_MultiDayWindow_IsShownAsARange()
    {
        var data = AlertData() with { WindowFrom = new DateOnly(2026, 12, 17), WindowTo = Day };

        AlertEmailTemplate.Render(data).TextBody.ShouldContain("Okres: 2026-12-17 – 2026-12-19");
    }

    // ---- Reminders ----

    private SendReminderHandler ReminderHandler(ReminderRecipient? recipient)
    {
        var reader = Substitute.For<IReminderRecipientReader>();
        reader.GetAsync(default, default, default, default).ReturnsForAnyArgs(recipient);
        return new SendReminderHandler(reader, _sender);
    }

    [Fact]
    public async Task Reminder_UnknownRecipient_IsSkipped()
    {
        (await ReminderHandler(null).HandleAsync(TestUsers.Owner, Day, Slot.Morning, CancellationToken.None))
            .ShouldBe(ReminderOutcome.SkippedMissing);
        await _sender.DidNotReceiveWithAnyArgs().SendAsync(default!, default);
    }

    [Fact]
    public async Task Reminder_OptedOut_IsSkippedEvenIfTheSlotIsAlsoMeasured()
    {
        var outcome = await ReminderHandler(new ReminderRecipient("a@example.test", "Ala", OptedOut: true, SlotHasSession: true))
            .HandleAsync(TestUsers.Owner, Day, Slot.Morning, CancellationToken.None);

        outcome.ShouldBe(ReminderOutcome.SkippedOptedOut);
    }

    [Fact]
    public async Task Reminder_SlotMeasuredMeanwhile_IsSkipped()
    {
        var outcome = await ReminderHandler(new ReminderRecipient("a@example.test", "Ala", false, SlotHasSession: true))
            .HandleAsync(TestUsers.Owner, Day, Slot.Morning, CancellationToken.None);

        outcome.ShouldBe(ReminderOutcome.SkippedMeasured);
        await _sender.DidNotReceiveWithAnyArgs().SendAsync(default!, default);
    }

    [Theory]
    [InlineData(Slot.Morning, "poranny")]
    [InlineData(Slot.Evening, "wieczorny")]
    public async Task Reminder_Due_IsSentWithTheSlotInTheSubject(Slot slot, string word)
    {
        var outcome = await ReminderHandler(new ReminderRecipient("a@example.test", "Ala", false, false))
            .HandleAsync(TestUsers.Owner, Day, slot, CancellationToken.None);

        outcome.ShouldBe(ReminderOutcome.Sent);
        var message = Sent();
        message.Subject.ShouldContain(word);
        message.TextBody.ShouldContain("2026-12-19");
        message.TextBody.ShouldContain(AlertEmailTemplate.Disclaimer);
    }

    [Fact]
    public void ReminderTemplate_UnknownSlot_Throws()
    {
        Should.Throw<ArgumentOutOfRangeException>(
            () => ReminderEmailTemplate.Render(new ReminderRecipient("a@example.test", "Ala", false, false), Day, (Slot)7));
    }

    // ---- Dispatcher ----

    [Fact]
    public async Task Dispatch_NoMissingSlots_DoesNotCallTheDispatcher()
    {
        var zones = Substitute.For<ITimeZoneCatalog>();
        zones.EnsureMappedAsync(default!, default).ReturnsForAnyArgs(["Mars/Base"]);
        var query = Substitute.For<IMissingSlotQuery>();
        query.FindAsync(default, default!, default!, default).ReturnsForAnyArgs([]);
        var dispatcher = Substitute.For<IReminderDispatcher>();
        var handler = new DispatchSlotRemindersHandler(TimeProvider.System, zones, query, dispatcher, new ReminderOptions());

        var result = await handler.HandleAsync(CancellationToken.None);

        result.Queued.ShouldBe(0);
        result.UnmappedZones.ShouldBe(["Mars/Base"]);
        await dispatcher.DidNotReceiveWithAnyArgs().EnqueueAsync(default!, default, default);
    }

    [Fact]
    public async Task Dispatch_MissingSlots_AreEnqueuedAtTheClockInstant()
    {
        var now = new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);
        var slots = new List<MissingSlot> { new(TestUsers.Owner, Day, Slot.Morning, now.AddHours(-1)) };
        var zones = Substitute.For<ITimeZoneCatalog>();
        zones.EnsureMappedAsync(default!, default).ReturnsForAnyArgs([]);
        var query = Substitute.For<IMissingSlotQuery>();
        query.FindAsync(default, default!, default!, default).ReturnsForAnyArgs(slots);
        var dispatcher = Substitute.For<IReminderDispatcher>();
        dispatcher.EnqueueAsync(default!, default, default).ReturnsForAnyArgs(1);
        var handler = new DispatchSlotRemindersHandler(new BpBastion.TestSupport.FakeClock(now), zones, query, dispatcher, new ReminderOptions());

        var result = await handler.HandleAsync(CancellationToken.None);

        result.Queued.ShouldBe(1);
        await query.Received(1).FindAsync(now, BpBastion.Application.Settings.EffectiveUserSettings.Default, Arg.Any<ReminderOptions>(), Arg.Any<CancellationToken>());
        await dispatcher.Received(1).EnqueueAsync(slots, now, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(0, 100, false)]
    [InlineData(1, 100, true)]
    [InlineData(2880, 100, true)] // 2 days
    [InlineData(2881, 100, false)]
    [InlineData(60, 0, false)]
    [InlineData(60, 10_000, true)]
    [InlineData(60, 10_001, false)]
    public void ReminderOptions_Validation_Bounds(int maxOverdueMinutes, int batch, bool valid)
    {
        var options = new ReminderOptions { MaxOverdue = TimeSpan.FromMinutes(maxOverdueMinutes), BatchSize = batch };

        (options.Validate().Count == 0).ShouldBe(valid);
    }
}
