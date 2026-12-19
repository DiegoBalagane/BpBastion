using BpBastion.Domain.Common;
using BpBastion.Domain.Measurements;

namespace BpBastion.Domain.Settings;

/// <summary>Stable error codes of threshold configuration (ADR 0005).</summary>
public static class ThresholdErrors
{
    public static readonly Error OutOfRange = Error.Validation(
        "settings.thresholds_out_of_range",
        $"Systolic thresholds must be within {PlausibleRanges.SystolicMin}–{PlausibleRanges.SystolicMax} mmHg "
        + $"and diastolic thresholds within {PlausibleRanges.DiastolicMin}–{PlausibleRanges.DiastolicMax} mmHg.");

    public static readonly Error NotOrdered = Error.Validation(
        "settings.thresholds_not_ordered",
        "Thresholds must satisfy normal ≤ elevated < critical for both systolic and diastolic pressure.");
}
