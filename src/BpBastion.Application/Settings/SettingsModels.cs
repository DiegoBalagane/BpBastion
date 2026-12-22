using BpBastion.Domain.Common;

namespace BpBastion.Application.Settings;

public sealed record ThresholdsDto(
    int NormalSystolicBelow,
    int NormalDiastolicBelow,
    int ElevatedSystolicFrom,
    int ElevatedDiastolicFrom,
    int CriticalSystolicFrom,
    int CriticalDiastolicFrom);

/// <summary>The settings screen (US-7, spec 5.8): preferences plus the profile fields kept by the identity store.</summary>
public sealed record SettingsView(
    string TimeZoneId,
    TimeOnly MorningSlotTime,
    TimeOnly EveningSlotTime,
    int GraceMinutes,
    ThresholdsDto Thresholds,
    bool ReminderOptOut,
    string DisplayName,
    string Email,
    string? PendingEmail = null);

public sealed record UpdateSettingsCommand(
    UserId UserId,
    string TimeZoneId,
    TimeOnly MorningSlotTime,
    TimeOnly EveningSlotTime,
    int GraceMinutes,
    ThresholdsDto Thresholds,
    bool ReminderOptOut,
    string DisplayName,
    string Email,
    string? CurrentPassword);
