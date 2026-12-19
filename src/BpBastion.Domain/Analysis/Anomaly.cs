namespace BpBastion.Domain.Analysis;

/// <summary>Inclusive range of local dates a detector looked at (part of the alert dedup key, BR-13).</summary>
public sealed record DataWindow
{
    public DataWindow(DateOnly from, DateOnly to)
    {
        if (to < from)
        {
            throw new ArgumentException("Window end must not precede its start.", nameof(to));
        }

        From = from;
        To = to;
    }

    public DateOnly From { get; }

    public DateOnly To { get; }
}

/// <summary>
/// A detector finding (spec 3.3). <see cref="Explanation"/> is a Polish template sentence for the UI;
/// <see cref="Evidence"/> holds named numbers (values, score, p-value) serialized to JSON by Infrastructure.
/// <see cref="SubjectKey"/> tells apart findings that share detector and window (e.g. the slot); it is part of
/// the alert dedup key (BR-13).
/// </summary>
public sealed record Anomaly(
    DetectorId DetectorId,
    AnomalyType Type,
    AnomalySeverity Severity,
    DateTimeOffset OccurredAtUtc,
    DataWindow Window,
    string Explanation,
    IReadOnlyDictionary<string, decimal> Evidence,
    string SubjectKey = "");
