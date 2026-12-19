namespace BpBastion.Application.Settings;

/// <summary>
/// The settings the use cases need, with defaults applied when the user never saved any (US-7).
/// </summary>
public sealed record EffectiveUserSettings(
    string TimeZoneId,
    TimeOnly MorningSlotTime,
    TimeOnly EveningSlotTime,
    TimeSpan Grace)
{
    public const string DefaultTimeZoneId = "Europe/Warsaw";

    public static readonly TimeOnly DefaultMorningSlotTime = new(7, 0);

    public static readonly TimeOnly DefaultEveningSlotTime = new(20, 0);

    /// <summary>BR-12.</summary>
    public static readonly TimeSpan DefaultGrace = TimeSpan.FromHours(2);

    public static EffectiveUserSettings Default { get; } = new(
        DefaultTimeZoneId,
        DefaultMorningSlotTime,
        DefaultEveningSlotTime,
        DefaultGrace);

    /// <summary>
    /// Resolves the IANA id (ADR 0003). A stored id the host cannot resolve is a configuration fault, not a
    /// user error, so it throws instead of silently falling back to another zone.
    /// </summary>
    public TimeZoneInfo ResolveTimeZone() => TimeZoneInfo.FindSystemTimeZoneById(TimeZoneId);

    public TimeOnly SlotTime(Domain.Measurements.Slot slot) => slot switch
    {
        Domain.Measurements.Slot.Morning => MorningSlotTime,
        Domain.Measurements.Slot.Evening => EveningSlotTime,
        _ => throw new ArgumentOutOfRangeException(nameof(slot), slot, "Unknown slot."),
    };
}
