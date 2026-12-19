using BpBastion.Domain.Measurements;
using BpBastion.Domain.Settings;

namespace BpBastion.Domain.Analysis;

/// <summary>
/// Domain service with the threshold rules. Pure functions, no state.
/// </summary>
public static class BloodPressureClassifier
{
    /// <summary>
    /// BR-5 on the exact (unrounded) home average:
    /// Normal when SBP &lt; normal AND DBP &lt; normal; Elevated when SBP ≥ elevated OR DBP ≥ elevated; otherwise Borderline.
    /// </summary>
    public static ReadingClassification Classify(BloodPressureAverage average, ThresholdProfile thresholds)
    {
        ArgumentNullException.ThrowIfNull(average);
        ArgumentNullException.ThrowIfNull(thresholds);

        // Elevated is checked first; with a valid profile (normal ≤ elevated) the classes cannot overlap anyway.
        if (average.Systolic >= thresholds.ElevatedSystolicFrom || average.Diastolic >= thresholds.ElevatedDiastolicFrom)
        {
            return ReadingClassification.Elevated;
        }

        if (average.Systolic < thresholds.NormalSystolicBelow && average.Diastolic < thresholds.NormalDiastolicBelow)
        {
            return ReadingClassification.Normal;
        }

        return ReadingClassification.Borderline;
    }

    /// <summary>BR-7: a single reading with SBP ≥ critical OR DBP ≥ critical triggers an immediate alert.</summary>
    public static bool IsCritical(BloodPressure reading, ThresholdProfile thresholds)
    {
        ArgumentNullException.ThrowIfNull(reading);
        ArgumentNullException.ThrowIfNull(thresholds);

        return reading.Systolic >= thresholds.CriticalSystolicFrom
            || reading.Diastolic >= thresholds.CriticalDiastolicFrom;
    }
}
