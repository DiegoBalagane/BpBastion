using BpBastion.Application.Analysis;
using BpBastion.Application.Tests.Fakes;
using BpBastion.Domain.Analysis;
using BpBastion.Domain.Common;
using BpBastion.TestSupport;

namespace BpBastion.Application.Tests.Analysis;

public class AlertHandlersTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Day = new(2026, 12, 19);

    private readonly FakeClock _clock = new(Now);
    private readonly InMemoryAlerts _alerts = new();
    private readonly CountingUnitOfWork _unitOfWork = new();

    private Alert SeedAlert(UserId user, string subject = "morning")
    {
        var alert = Alert.Raise(
            user,
            new Anomaly(
                new DetectorId("critical-threshold"),
                AnomalyType.CriticalReading,
                AnomalySeverity.Critical,
                Now,
                new DataWindow(Day, Day),
                "text",
                new Dictionary<string, decimal> { ["maxSystolic"] = 190m },
                subject),
            _clock);
        _alerts.Seed(alert);
        return alert;
    }

    // ---- List ----

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("open", AlertStatus.Open)]
    [InlineData("OPEN", AlertStatus.Open)]
    [InlineData("Acknowledged", AlertStatus.Acknowledged)]
    [InlineData("superseded", AlertStatus.Superseded)]
    public async Task List_ParsesTheStatusFilterCaseInsensitively(string? status, AlertStatus? expected)
    {
        var handler = new ListAlertsHandler(_alerts);

        var result = await handler.HandleAsync(TestUsers.Owner, status, CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        _alerts.LastListStatus.ShouldBe(expected);
        _alerts.LastListLimit.ShouldBe(ListAlertsHandler.MaxAlerts);
    }

    [Theory]
    [InlineData("closed")]
    [InlineData("op en")]
    public async Task List_UnknownStatus_IsAValidationError_AndTheRepositoryIsNotQueried(string status)
    {
        var result = await new ListAlertsHandler(_alerts).HandleAsync(TestUsers.Owner, status, CancellationToken.None);

        result.Error.ShouldBe(AlertErrors.InvalidStatus);
        result.Error.Type.ShouldBe(ErrorType.Validation);
        _alerts.LastListLimit.ShouldBeNull();
    }

    [Fact]
    public async Task List_ReturnsOnlyTheCallersAlerts()
    {
        var mine = SeedAlert(TestUsers.Owner);
        SeedAlert(TestUsers.Stranger);

        var result = await new ListAlertsHandler(_alerts).HandleAsync(TestUsers.Owner, null, CancellationToken.None);

        result.Value.ShouldHaveSingleItem().Id.ShouldBe(mine.Id.Value);
    }

    // ---- Acknowledge ----

    [Fact]
    public async Task Acknowledge_OwnAlert_MarksItAcknowledgedAndSaves()
    {
        var alert = SeedAlert(TestUsers.Owner);
        _clock.Advance(TimeSpan.FromMinutes(10));

        var result = await new AcknowledgeAlertHandler(_alerts, _unitOfWork, _clock)
            .HandleAsync(TestUsers.Owner, alert.Id, CancellationToken.None);

        result.Value.Status.ShouldBe(AlertStatus.Acknowledged);
        result.Value.AcknowledgedAtUtc.ShouldBe(Now.AddMinutes(10));
        _unitOfWork.Saves.ShouldBe(1);
    }

    [Fact]
    public async Task Acknowledge_AnotherUsersAlert_IsNotFoundAndStaysOpen()
    {
        var foreign = SeedAlert(TestUsers.Stranger);

        var result = await new AcknowledgeAlertHandler(_alerts, _unitOfWork, _clock)
            .HandleAsync(TestUsers.Owner, foreign.Id, CancellationToken.None);

        result.Error.ShouldBe(AlertErrors.NotFound);
        result.Error.Type.ShouldBe(ErrorType.NotFound);
        foreign.Status.ShouldBe(AlertStatus.Open);
        _unitOfWork.Saves.ShouldBe(0);
    }

    [Fact]
    public async Task Acknowledge_UnknownId_IsNotFound()
    {
        var result = await new AcknowledgeAlertHandler(_alerts, _unitOfWork, _clock)
            .HandleAsync(TestUsers.Owner, new AlertId(Guid.NewGuid()), CancellationToken.None);

        result.Error.ShouldBe(AlertErrors.NotFound);
    }
}
