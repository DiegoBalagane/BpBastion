using BpBastion.Domain.Common;
using BpBastion.Domain.Measurements;

namespace BpBastion.Domain.Settings;

/// <summary>
/// Per-user thresholds in mmHg (BR-5, BR-7). Owned by the Settings context and passed to analysis.
/// "Below" bounds are exclusive, "From" bounds are inclusive.
/// </summary>
public sealed record ThresholdProfile
{
    /// <summary>
    /// Limits within which a user may tune thresholds (US-7). The upper limits keep BR-5 and BR-7 alerts reachable:
    /// no setting can disable the critical alert.
    /// </summary>
    public static class Bounds
    {
        public const int NormalSystolicMin = 100;
        public const int NormalSystolicMax = 140;
        public const int NormalDiastolicMin = 60;
        public const int NormalDiastolicMax = 90;
        public const int ElevatedSystolicMin = 100;
        public const int ElevatedSystolicMax = 160;
        public const int ElevatedDiastolicMin = 60;
        public const int ElevatedDiastolicMax = 100;
        public const int CriticalSystolicMin = 160;
        public const int CriticalSystolicMax = 200;
        public const int CriticalDiastolicMin = 100;
        public const int CriticalDiastolicMax = 120;

        public static string Describe() =>
            $"normal below {NormalSystolicMin}–{NormalSystolicMax}/{NormalDiastolicMin}–{NormalDiastolicMax}, "
            + $"elevated from {ElevatedSystolicMin}–{ElevatedSystolicMax}/{ElevatedDiastolicMin}–{ElevatedDiastolicMax}, "
            + $"critical from {CriticalSystolicMin}–{CriticalSystolicMax}/{CriticalDiastolicMin}–{CriticalDiastolicMax} mmHg";
    }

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

        if (normalSystolicBelow is < Bounds.NormalSystolicMin or > Bounds.NormalSystolicMax
            || normalDiastolicBelow is < Bounds.NormalDiastolicMin or > Bounds.NormalDiastolicMax
            || elevatedSystolicFrom is < Bounds.ElevatedSystolicMin or > Bounds.ElevatedSystolicMax
            || elevatedDiastolicFrom is < Bounds.ElevatedDiastolicMin or > Bounds.ElevatedDiastolicMax
            || criticalSystolicFrom is < Bounds.CriticalSystolicMin or > Bounds.CriticalSystolicMax
            || criticalDiastolicFrom is < Bounds.CriticalDiastolicMin or > Bounds.CriticalDiastolicMax)
        {
            return ThresholdErrors.OutsideSafeBounds;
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
