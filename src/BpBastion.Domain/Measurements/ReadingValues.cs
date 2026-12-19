namespace BpBastion.Domain.Measurements;

/// <summary>
/// The user-entered values of one reading; every part is already validated by its own factory.
/// </summary>
public sealed record ReadingValues
{
    public ReadingValues(BloodPressure bloodPressure, Pulse? pulse = null, ReadingNote? note = null)
    {
        ArgumentNullException.ThrowIfNull(bloodPressure);
        BloodPressure = bloodPressure;
        Pulse = pulse;
        Note = note;
    }

    public BloodPressure BloodPressure { get; }

    public Pulse? Pulse { get; }

    public ReadingNote? Note { get; }
}
