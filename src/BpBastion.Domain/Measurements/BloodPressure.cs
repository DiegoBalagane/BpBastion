using BpBastion.Domain.Common;

namespace BpBastion.Domain.Measurements;

/// <summary>
/// A single systolic/diastolic pair in mmHg. Valid by construction (BR-1, BR-2).
/// </summary>
public sealed record BloodPressure
{
    // Parameterless constructor for ORM rehydration only (complex-type mapping).
    private BloodPressure()
    {
    }

    private BloodPressure(int systolic, int diastolic)
    {
        Systolic = systolic;
        Diastolic = diastolic;
    }

    public int Systolic { get; }

    public int Diastolic { get; }

    /// <summary>BR-11: pulse pressure = SBP − DBP.</summary>
    public int PulsePressure => Systolic - Diastolic;

    public static Result<BloodPressure> Create(int systolic, int diastolic)
    {
        if (systolic is < PlausibleRanges.SystolicMin or > PlausibleRanges.SystolicMax)
        {
            return MeasurementErrors.SystolicOutOfRange;
        }

        if (diastolic is < PlausibleRanges.DiastolicMin or > PlausibleRanges.DiastolicMax)
        {
            return MeasurementErrors.DiastolicOutOfRange;
        }

        if (systolic <= diastolic)
        {
            return MeasurementErrors.SystolicNotAboveDiastolic;
        }

        return new BloodPressure(systolic, diastolic);
    }
}
