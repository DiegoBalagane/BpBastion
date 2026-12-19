namespace BpBastion.Domain.Measurements;

/// <summary>
/// One reading inside a session. Mutated only through <see cref="MeasurementDay"/>.
/// </summary>
public sealed class Reading
{
    // Parameterless constructor for ORM rehydration only; values are written by the persistence layer.
    private Reading() => Values = null!;

    private Reading(ReadingId id, ReadingValues values, DateTimeOffset measuredAtUtc, bool isBackfilled)
    {
        Id = id;
        Values = values;
        MeasuredAtUtc = measuredAtUtc;
        IsBackfilled = isBackfilled;
    }

    public ReadingId Id { get; }

    public ReadingValues Values { get; private set; }

    public BloodPressure BloodPressure => Values.BloodPressure;

    public Pulse? Pulse => Values.Pulse;

    public ReadingNote? Note => Values.Note;

    /// <summary>Instant of measurement, always with a zero offset.</summary>
    public DateTimeOffset MeasuredAtUtc { get; }

    /// <summary>BR-4: recorded on a later local day than the one it was measured on.</summary>
    public bool IsBackfilled { get; }

    internal static Reading Create(ReadingId id, ReadingValues values, DateTimeOffset measuredAtUtc, bool isBackfilled) =>
        new(id, values, measuredAtUtc, isBackfilled);

    internal void Correct(ReadingValues values) => Values = values;
}
