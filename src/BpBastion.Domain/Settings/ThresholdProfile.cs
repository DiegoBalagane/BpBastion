using BpBastion.Domain.Common;
using BpBastion.Domain.Measurements;

namespace BpBastion.Domain.Settings;

/// <summary>
/// Per-user thresholds in mmHg (BR-5, BR-7). Owned by the Settings context and passed to analysis.
/// "Below" bounds are exclusive, "From" bounds are inclusive.
/// </summary>
public sealed record ThresholdProfile
{
    /// <summary>Defaults: BR-5 home thresholds, BR-7 critical values (to be confirmed with a physician).</summary>
    public static readonly ThresholdProfile Default = new(130, 80, 135, 85, 180, 110);

    private ThresholdProfile(
        int normalSystolicBelow,
        int normalDiastolicBelow,
        int elevatedSystolicFrom,
        int elevatedDiastolicFrom,
        int criticalSystolicFrom,
        int criticalDiastolicFrom)
    {
        NormalSystolicBelow = normalSystolicBelow;
        NormalDiastolicBelow = normalDiastolicBelow;
        ElevatedSystolicFrom = elevatedSystolicFrom;
        ElevatedDiastolicFrom = elevatedDiastolicFrom;
        CriticalSystolicFrom = criticalSystolicFrom;
        CriticalDiastolicFrom = criticalDiastolicFrom;
    }

    public int NormalSystolicBelow { get; }

    public int NormalDiastolicBelow { get; }

    public int ElevatedSystolicFrom { get; }

    public int ElevatedDiastolicFrom { get; }

    public int CriticalSystolicFrom { get; }

    public int CriticalDiastolicFrom { get; }

    /// <summary>
    /// Every value must lie in the BR-1 plausible range and the bands must be ordered
    /// normal ≤ elevated &lt; critical, so the BR-5 classes never overlap.
    /// </summary>
    public static Result<ThresholdProfile> Create(
        int normalSystolicBelow,
        int normalDiastolicBelow,
        int elevatedSystolicFrom,
        int elevatedDiastolicFrom,
        int criticalSystolicFrom,
        int criticalDiastolicFrom)
    {
        int[] systolic = [normalSystolicBelow, elevatedSystolicFrom, criticalSystolicFrom];
        int[] diastolic = [normalDiastolicBelow, elevatedDiastolicFrom, criticalDiastolicFrom];
        if (Array.Exists(systolic, v => v is < PlausibleRanges.SystolicMin or > PlausibleRanges.SystolicMax)
            || Array.Exists(diastolic, v => v is < PlausibleRanges.DiastolicMin or > PlausibleRanges.DiastolicMax))
        {
            return ThresholdErrors.OutOfRange;
        }

        if (normalSystolicBelow > elevatedSystolicFrom
            || elevatedSystolicFrom >= criticalSystolicFrom
            || normalDiastolicBelow > elevatedDiastolicFrom
            || elevatedDiastolicFrom >= criticalDiastolicFrom)
        {
            return ThresholdErrors.NotOrdered;
        }

        return new ThresholdProfile(
            normalSystolicBelow,
            normalDiastolicBelow,
            elevatedSystolicFrom,
            elevatedDiastolicFrom,
            criticalSystolicFrom,
            criticalDiastolicFrom);
    }
}
