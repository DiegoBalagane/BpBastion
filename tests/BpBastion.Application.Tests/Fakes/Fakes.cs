using BpBastion.Application.Abstractions;
using BpBastion.Application.Analysis;
using BpBastion.Application.Measurements;
using BpBastion.Application.Settings;
using BpBastion.Domain.Analysis;
using BpBastion.Domain.Common;
using BpBastion.Domain.Measurements;
using BpBastion.Domain.Settings;

namespace BpBastion.Application.Tests.Fakes;

internal static class TestUsers
{
    public static readonly UserId Owner = new(Guid.Parse("11111111-1111-1111-1111-111111111111"));

    public static readonly UserId Stranger = new(Guid.Parse("22222222-2222-2222-2222-222222222222"));
}

/// <summary>Repository over a dictionary that enforces the same per-user scoping the real one must.</summary>
internal sealed class InMemoryMeasurementDays : IMeasurementDayRepository
{
    private readonly List<MeasurementDay> _days = [];

    public IReadOnlyList<MeasurementDay> All => _days;

    public Task<MeasurementDay?> GetByUserAndDateAsync(UserId userId, DateOnly localDate, CancellationToken cancellationToken) =>
        Task.FromResult(_days.Find(d => d.UserId == userId && d.LocalDate == localDate));

    public Task<MeasurementDay?> GetByUserAndReadingIdAsync(UserId userId, ReadingId readingId, CancellationToken cancellationToken) =>
        Task.FromResult(_days.Find(d => d.UserId == userId && d.Sessions.Any(s => s.Readings.Any(r => r.Id == readingId))));

    public Task<MeasurementDay?> FindReadOnlyAsync(UserId userId, DateOnly localDate, CancellationToken cancellationToken) =>
        GetByUserAndDateAsync(userId, localDate, cancellationToken);

    public void Add(MeasurementDay day) => _days.Add(day);
}

internal sealed class CountingUnitOfWork : IUnitOfWork
{
    public int Saves { get; private set; }

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        Saves++;
        return Task.CompletedTask;
    }
}

internal sealed class StubSettingsReader(EffectiveUserSettings? settings = null) : IUserSettingsReader
{
    public Task<EffectiveUserSettings> GetAsync(UserId userId, CancellationToken cancellationToken) =>
        Task.FromResult(settings ?? EffectiveUserSettings.Default);
}

internal sealed class RecordingMetrics : IBpMetrics
{
    public List<string> RecordedSlots { get; } = [];

    public void ReadingRecorded(string slot) => RecordedSlots.Add(slot);

    public void AnomalyDetected(string detector, string severity)
    {
    }

    public void ReportCompleted(TimeSpan duration)
    {
    }

    public void ReportFailed(string failureCode, string failedStep)
    {
    }

    public void SqlQueryExecuted(string query, TimeSpan duration, bool succeeded)
    {
    }
}

internal sealed class InlineTransactionRunner : ITransactionRunner
{
    public int Runs { get; private set; }

    public Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken)
    {
        Runs++;
        return work(cancellationToken);
    }
}

internal sealed class InMemoryAlerts : IAlertRepository
{
    private readonly List<Alert> _alerts = [];

    public List<(UserId User, DateOnly From, DateOnly To, IReadOnlyCollection<DetectorId> Evaluated, IReadOnlyCollection<string> Found)> Reconciliations { get; } = [];

    public List<AlertDayFlag> DayFlags { get; } = [];

    public int? LastListLimit { get; private set; }

    public AlertStatus? LastListStatus { get; private set; }

    public void Seed(Alert alert) => _alerts.Add(alert);

    public Task<Alert?> GetByUserAndIdAsync(UserId userId, AlertId id, CancellationToken cancellationToken) =>
        Task.FromResult(_alerts.Find(a => a.UserId == userId && a.Id == id));

    public Task<IReadOnlyList<AlertView>> ListAsync(UserId userId, AlertStatus? status, int limit, CancellationToken cancellationToken)
    {
        LastListStatus = status;
        LastListLimit = limit;
        IReadOnlyList<AlertView> views =
        [
            .. _alerts.Where(a => a.UserId == userId && (status is null || a.Status == status)).Select(AlertView.From).Take(limit),
        ];
        return Task.FromResult(views);
    }

    public Task<IReadOnlyList<AlertDayFlag>> ListDayFlagsAsync(UserId userId, DateOnly rangeStart, DateOnly rangeEnd, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<AlertDayFlag>>([.. DayFlags]);

    public Task<int> AddNewAsync(IReadOnlyList<Alert> alerts, CancellationToken cancellationToken)
    {
        var added = 0;
        foreach (var alert in alerts.Where(a => !_alerts.Exists(e => e.DedupKey == a.DedupKey)))
        {
            _alerts.Add(alert);
            added++;
        }

        return Task.FromResult(added);
    }

    public Task<(int Superseded, int Reopened)> ReconcileAsync(
        UserId userId,
        DateOnly rangeStart,
        DateOnly rangeEnd,
        IReadOnlyCollection<DetectorId> evaluated,
        IReadOnlyCollection<string> foundKeys,
        CancellationToken cancellationToken)
    {
        Reconciliations.Add((userId, rangeStart, rangeEnd, evaluated, foundKeys));
        return Task.FromResult((0, 0));
    }
}
