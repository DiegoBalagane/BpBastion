using BpBastion.Domain.Common;

namespace BpBastion.Domain.Settings;

/// <summary>
/// Per-user preferences (US-7): slot times, IANA time zone, reminder grace period (BR-12), thresholds and the
/// reminder opt-out. Aggregate id is the owning user. Syntactic validation (zone id, ranges) is the use case's job.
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
    public string TimeZoneId { get; private set; }

    public TimeOnly MorningSlotTime { get; private set; }

    public TimeOnly EveningSlotTime { get; private set; }

    /// <summary>BR-12: a slot is overdue after its time plus this grace (default 2 h).</summary>
    public int GraceMinutes { get; private set; }

    public ThresholdProfile Thresholds { get; private set; } = ThresholdProfile.Default;

    /// <summary>US-7: the user does not want reminders. Alerts (BR-7) are never affected by it.</summary>
    public bool ReminderOptOut { get; private set; }

    public static UserSettings Create(
        UserId userId,
        string timeZoneId,
        TimeOnly morningSlotTime,
        TimeOnly eveningSlotTime,
        int graceMinutes,
        ThresholdProfile thresholds,
        bool reminderOptOut = false)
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
            ReminderOptOut = reminderOptOut,
        };
    }

    public void Replace(
        string timeZoneId,
        TimeOnly morningSlotTime,
        TimeOnly eveningSlotTime,
        int graceMinutes,
        ThresholdProfile thresholds,
        bool reminderOptOut)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(timeZoneId);
        ArgumentNullException.ThrowIfNull(thresholds);
        TimeZoneId = timeZoneId;
        MorningSlotTime = morningSlotTime;
        EveningSlotTime = eveningSlotTime;
        GraceMinutes = graceMinutes;
        Thresholds = thresholds;
        ReminderOptOut = reminderOptOut;
    }
}
