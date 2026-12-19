using BpBastion.Domain.Common;

namespace BpBastion.Domain.Settings;

/// <summary>
/// Per-user preferences (US-7): slot times, IANA time zone, reminder grace period (BR-12) and thresholds.
/// Aggregate id is the owning user. Mutation and validation arrive with the settings use case.
/// </summary>
public sealed class UserSettings : AggregateRoot<UserId>
{
    private UserSettings(
        UserId id,
        string timeZoneId,
        TimeOnly morningSlotTime,
        TimeOnly eveningSlotTime,
        int graceMinutes)
        : base(id)
    {
        TimeZoneId = timeZoneId;
        MorningSlotTime = morningSlotTime;
        EveningSlotTime = eveningSlotTime;
        GraceMinutes = graceMinutes;
    }

    /// <summary>IANA identifier; resolved to <see cref="TimeZoneInfo"/> by Application (ADR 0003).</summary>
    public string TimeZoneId { get; }

    public TimeOnly MorningSlotTime { get; }

    public TimeOnly EveningSlotTime { get; }

    /// <summary>BR-12: a slot is overdue after its time plus this grace (default 2 h).</summary>
    public int GraceMinutes { get; }

    public ThresholdProfile Thresholds { get; private set; } = ThresholdProfile.Default;

    public static UserSettings Create(
        UserId userId,
        string timeZoneId,
        TimeOnly morningSlotTime,
        TimeOnly eveningSlotTime,
        int graceMinutes,
        ThresholdProfile thresholds)
    {
        if (userId.IsEmpty)
        {
            throw new ArgumentException("User id must not be empty.", nameof(userId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(timeZoneId);
        ArgumentNullException.ThrowIfNull(thresholds);
        return new UserSettings(userId, timeZoneId, morningSlotTime, eveningSlotTime, graceMinutes)
        {
            Thresholds = thresholds,
        };
    }
}
