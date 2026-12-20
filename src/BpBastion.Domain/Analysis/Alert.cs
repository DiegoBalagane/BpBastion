using System.Globalization;
using BpBastion.Domain.Common;

namespace BpBastion.Domain.Analysis;

/// <summary>
/// A persisted detector finding (spec 5.3). The dedup key makes raising idempotent (BR-13): the same user,
/// detector, data window and subject always produce the same key.
/// </summary>
public sealed class Alert : AggregateRoot<AlertId>
{
    public const int DedupKeyMaxLength = 160;

    // Parameterless constructor for ORM rehydration only.
    private Alert()
        : base(default)
    {
        DedupKey = string.Empty;
        Explanation = string.Empty;
        Evidence = new Dictionary<string, decimal>();
    }

    private Alert(AlertId id, UserId userId, Anomaly anomaly, string dedupKey, DateTimeOffset createdAtUtc)
        : base(id)
    {
        UserId = userId;
        DetectorId = anomaly.DetectorId;
        Type = anomaly.Type;
        Severity = anomaly.Severity;
        WindowFrom = anomaly.Window.From;
        WindowTo = anomaly.Window.To;
        OccurredAtUtc = anomaly.OccurredAtUtc;
        Explanation = anomaly.Explanation;
        Evidence = new Dictionary<string, decimal>(anomaly.Evidence);
        Status = AlertStatus.Open;
        DedupKey = dedupKey;
        CreatedAtUtc = createdAtUtc;
    }

    public UserId UserId { get; private set; }

    public DetectorId DetectorId { get; private set; }

    public AnomalyType Type { get; private set; }

    public AnomalySeverity Severity { get; private set; }

    public DateOnly WindowFrom { get; private set; }

    public DateOnly WindowTo { get; private set; }

    public DataWindow Window => new(WindowFrom, WindowTo);

    public DateTimeOffset OccurredAtUtc { get; private set; }

    /// <summary>Polish template sentence for the UI.</summary>
    public string Explanation { get; private set; }

    /// <summary>Named numbers behind the finding. Health data: lives only in the database and API responses.</summary>
    public IReadOnlyDictionary<string, decimal> Evidence { get; private set; }

    public AlertStatus Status { get; private set; }

    public string DedupKey { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public DateTimeOffset? AcknowledgedAtUtc { get; private set; }

    public static Alert Raise(UserId userId, Anomaly anomaly, TimeProvider clock)
    {
        if (userId.IsEmpty)
        {
            throw new ArgumentException("User id must not be empty.", nameof(userId));
        }

        ArgumentNullException.ThrowIfNull(anomaly);
        ArgumentNullException.ThrowIfNull(clock);
        var alert = new Alert(AlertId.New(clock), userId, anomaly, BuildDedupKey(userId, anomaly), clock.GetUtcNow());
        alert.Raise(new AlertRaised(
            alert.Id, userId, alert.DetectorId, alert.Severity, alert.WindowFrom, alert.WindowTo, alert.OccurredAtUtc));
        return alert;
    }

    /// <summary>BR-13: <c>user:detector:from:to:subject</c>, all ASCII, so it fits a unique index.</summary>
    public static string BuildDedupKey(UserId userId, Anomaly anomaly)
    {
        ArgumentNullException.ThrowIfNull(anomaly);
        var key = string.Join(
            ':',
            userId.Value.ToString("N", CultureInfo.InvariantCulture),
            anomaly.DetectorId.Value,
            anomaly.Window.From.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
            anomaly.Window.To.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
            anomaly.SubjectKey);
        return key.Length <= DedupKeyMaxLength
            ? key
            : throw new InvalidOperationException("Alert dedup key exceeds its maximum length.");
    }

    /// <summary>Idempotent: acknowledging an acknowledged alert keeps the first acknowledgement time.</summary>
    public void Acknowledge(TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        if (Status == AlertStatus.Acknowledged)
        {
            return;
        }

        Status = AlertStatus.Acknowledged;
        AcknowledgedAtUtc = clock.GetUtcNow();
    }
}
