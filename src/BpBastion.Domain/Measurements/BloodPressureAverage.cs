namespace BpBastion.Domain.Measurements;

/// <summary>
/// Exact (unrounded) arithmetic mean of one or more readings (ADR 0004). Rounding is a presentation concern.
/// </summary>
public sealed record BloodPressureAverage
{
    private BloodPressureAverage(decimal systolic, decimal diastolic, decimal? pulse, int readingCount)
    {
        Systolic = systolic;
        Diastolic = diastolic;
        Pulse = pulse;
        ReadingCount = readingCount;
    }

    public decimal Systolic { get; }

    public decimal Diastolic { get; }

    /// <summary>Mean of the readings that carry a pulse; <c>null</c> when none does.</summary>
    public decimal? Pulse { get; }

    public int ReadingCount { get; }

    /// <summary>BR-11: pulse pressure of the average.</summary>
    public decimal PulsePressure => Systolic - Diastolic;

    public static BloodPressureAverage Of(IReadOnlyCollection<ReadingValues> readings)
    {
        ArgumentNullException.ThrowIfNull(readings);
        if (readings.Count == 0)
        {
            throw new ArgumentException("An average needs at least one reading.", nameof(readings));
        }

        decimal systolicSum = 0;
        decimal diastolicSum = 0;
        decimal pulseSum = 0;
        var pulseCount = 0;
        foreach (var reading in readings)
        {
            systolicSum += reading.BloodPressure.Systolic;
            diastolicSum += reading.BloodPressure.Diastolic;
            if (reading.Pulse is not null)
            {
                pulseSum += reading.Pulse.BeatsPerMinute;
                pulseCount++;
            }
        }

        return new BloodPressureAverage(
            systolicSum / readings.Count,
            diastolicSum / readings.Count,
            pulseCount == 0 ? null : pulseSum / pulseCount,
            readings.Count);
    }
}
