namespace BpBastion.Domain.Measurements;

/// <summary>
/// The 1–3 readings taken in one slot of one day (BR-3). Never empty: the day drops a session with its last reading.
/// </summary>
public sealed class MeasurementSession
{
    public const int MaxReadings = 3;

    private readonly List<Reading> _readings = [];

    private MeasurementSession(Slot slot) => Slot = slot;

    public Slot Slot { get; }

    public IReadOnlyList<Reading> Readings => _readings;

    /// <summary>Computed from the readings, never stored (ADR 0004).</summary>
    public BloodPressureAverage Average => BloodPressureAverage.Of(_readings.ConvertAll(r => r.Values));

    internal bool IsFull => _readings.Count >= MaxReadings;

    internal bool IsEmpty => _readings.Count == 0;

    internal static MeasurementSession Start(Slot slot, Reading firstReading)
    {
        var session = new MeasurementSession(slot);
        session._readings.Add(firstReading);
        return session;
    }

    internal void Add(Reading reading)
    {
        if (IsFull)
        {
            throw new InvalidOperationException("Session is full; the aggregate must check capacity first.");
        }

        _readings.Add(reading);
    }

    internal Reading? Find(ReadingId readingId) => _readings.Find(r => r.Id == readingId);

    internal void Remove(Reading reading) => _readings.Remove(reading);
}
