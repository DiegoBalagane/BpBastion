using BpBastion.Domain.Analysis;

namespace BpBastion.Application.Analysis;

/// <summary>API shape of an alert. <see cref="Evidence"/> is health data: never logged.</summary>
public sealed record AlertView(
    Guid Id,
    string DetectorId,
    AnomalyType Type,
    AnomalySeverity Severity,
    AlertStatus Status,
    DateOnly WindowFrom,
    DateOnly WindowTo,
    DateTimeOffset OccurredAtUtc,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? AcknowledgedAtUtc,
    string Explanation,
    IReadOnlyDictionary<string, decimal> Evidence)
{
    public static AlertView From(Alert alert)
    {
        ArgumentNullException.ThrowIfNull(alert);
        return new AlertView(
            alert.Id.Value,
            alert.DetectorId.Value,
            alert.Type,
            alert.Severity,
            alert.Status,
            alert.WindowFrom,
            alert.WindowTo,
            alert.OccurredAtUtc,
            alert.CreatedAtUtc,
            alert.AcknowledgedAtUtc,
            alert.Explanation,
            alert.Evidence);
    }
}
