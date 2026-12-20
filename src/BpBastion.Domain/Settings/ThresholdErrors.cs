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

    /// <summary>
    /// A user may tune thresholds but never push them so far that BR-5/BR-7 alerts cannot fire in practice
    /// (for example a critical level of 260/160 would silence the critical alert).
    /// </summary>
    public static readonly Error OutsideSafeBounds = Error.Validation(
        "settings.thresholds_outside_safe_bounds",
        $"Thresholds must stay within the safe bounds: {ThresholdProfile.Bounds.Describe()}.");
}
