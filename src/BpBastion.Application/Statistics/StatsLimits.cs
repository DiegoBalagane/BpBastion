namespace BpBastion.Application.Statistics;

/// <summary>Configurable bounds for the read endpoints (NFR-PERF: a query never covers more than this many days).</summary>
public sealed record StatsLimits(int MaxRangeDays)
{
    /// <summary>Five years including one leap day, inclusive of both ends.</summary>
    public const int DefaultMaxRangeDays = 1827;

    public static StatsLimits Default { get; } = new(DefaultMaxRangeDays);
}
