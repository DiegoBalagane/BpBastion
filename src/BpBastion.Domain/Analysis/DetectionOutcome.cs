namespace BpBastion.Domain.Analysis;

/// <summary>Result of running one detector.</summary>
public abstract record DetectionOutcome
{
    private DetectionOutcome()
    {
    }

    /// <summary>The detector had enough data; the list may be empty.</summary>
    public sealed record Completed(IReadOnlyList<Anomaly> Anomalies) : DetectionOutcome;

    /// <summary>BR-9: below the declared minimum, so no anomalies (and no alerts) are produced.</summary>
    public sealed record InsufficientData(MinimumData Required, int Available) : DetectionOutcome;
}
