namespace BpBastion.Domain.Analysis;

public enum DataUnit
{
    Readings = 1,
    Sessions = 2,
    Days = 3,
}

/// <summary>
/// BR-9: the least data a detector needs before it may report anomalies.
/// </summary>
public sealed record MinimumData
{
    /// <summary>For detectors that need no history (the critical threshold, a missing-slot check).</summary>
    public static readonly MinimumData None = new(0, DataUnit.Readings);

    public MinimumData(int count, DataUnit unit)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (!Enum.IsDefined(unit))
        {
            throw new ArgumentOutOfRangeException(nameof(unit));
        }

        Count = count;
        Unit = unit;
    }

    public int Count { get; }

    public DataUnit Unit { get; }

    public int AvailableIn(DetectionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Unit switch
        {
            DataUnit.Readings => context.Sessions.Sum(s => s.Readings.Count),
            DataUnit.Sessions => context.Sessions.Count,
            DataUnit.Days => context.Sessions.Select(s => s.LocalDate).Distinct().Count(),
            _ => throw new InvalidOperationException($"Unknown data unit {Unit}."),
        };
    }

    public bool IsMetBy(DetectionContext context) => AvailableIn(context) >= Count;
}
