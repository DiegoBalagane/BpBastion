using BpBastion.Application.Abstractions;
using BpBastion.Application.Identity;
using BpBastion.Domain.Common;
using BpBastion.Domain.Settings;

namespace BpBastion.Application.Settings;

public sealed class GetSettingsHandler(IUserSettingsRepository settings, IAccountService accounts)
{
    public async Task<Result<SettingsView>> HandleAsync(UserId userId, CancellationToken cancellationToken)
    {
        var profile = await accounts.GetProfileAsync(userId, cancellationToken);
        if (profile.IsFailure)
        {
            return profile.Error;
        }

        var saved = await settings.GetAsync(userId, cancellationToken);
        return saved is null
            ? new SettingsView(
                EffectiveUserSettings.DefaultTimeZoneId,
                EffectiveUserSettings.DefaultMorningSlotTime,
                EffectiveUserSettings.DefaultEveningSlotTime,
                (int)EffectiveUserSettings.DefaultGrace.TotalMinutes,
                ToDto(ThresholdProfile.Default),
                ReminderOptOut: false,
                profile.Value.DisplayName,
                profile.Value.Email,
                profile.Value.PendingEmail)
            : new SettingsView(
                saved.TimeZoneId,
                saved.MorningSlotTime,
                saved.EveningSlotTime,
                saved.GraceMinutes,
                ToDto(saved.Thresholds),
                saved.ReminderOptOut,
                profile.Value.DisplayName,
                profile.Value.Email,
                profile.Value.PendingEmail);
    }

    internal static ThresholdsDto ToDto(ThresholdProfile t) => new(
        t.NormalSystolicBelow,
        t.NormalDiastolicBelow,
        t.ElevatedSystolicFrom,
        t.ElevatedDiastolicFrom,
        t.CriticalSystolicFrom,
        t.CriticalDiastolicFrom);
}

/// <summary>
/// Full replacement of the user's settings. Everything is validated before the first write; the profile change
/// and the settings change then commit together.
/// </summary>
public sealed class UpdateSettingsHandler(
    IUserSettingsRepository settings,
    IAccountService accounts,
    ITransactionRunner transactions,
    IUnitOfWork unitOfWork,
    GetSettingsHandler reader)
{
    public async Task<Result<SettingsView>> HandleAsync(UpdateSettingsCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (!TimeZoneIds.IsValid(command.TimeZoneId))
        {
            return SettingsErrors.InvalidTimeZone;
        }

        if (command.MorningSlotTime >= command.EveningSlotTime
            || command.MorningSlotTime.Second != 0
            || command.EveningSlotTime.Second != 0
            || command.MorningSlotTime.Millisecond != 0
            || command.EveningSlotTime.Millisecond != 0)
        {
            return SettingsErrors.InvalidSlotTimes;
        }

        if (command.GraceMinutes is < 0 or > SettingsErrors.MaxGraceMinutes)
        {
            return SettingsErrors.InvalidGrace;
        }

        var t = command.Thresholds;
        var thresholds = ThresholdProfile.Create(
            t.NormalSystolicBelow,
            t.NormalDiastolicBelow,
            t.ElevatedSystolicFrom,
            t.ElevatedDiastolicFrom,
            t.CriticalSystolicFrom,
            t.CriticalDiastolicFrom);
        if (thresholds.IsFailure)
        {
            return thresholds.Error;
        }

        var displayName = AccountRules.NormalizeDisplayName(command.DisplayName);
        if (displayName is null)
        {
            return AccountErrors.InvalidDisplayName;
        }

        var email = AccountRules.NormalizeEmail(command.Email);
        if (email is null)
        {
            return AccountErrors.InvalidEmail;
        }

        var outcome = await transactions.ExecuteAsync(
            async ct =>
            {
                // The only step that can fail on business grounds runs first, so a failure leaves nothing to undo.
                var profile = await accounts.UpdateProfileAsync(
                    command.UserId, displayName, email, command.CurrentPassword, ct);
                if (profile.IsFailure)
                {
                    return profile;
                }

                var existing = await settings.GetAsync(command.UserId, ct);
                if (existing is null)
                {
                    settings.Add(UserSettings.Create(
                        command.UserId,
                        command.TimeZoneId,
                        command.MorningSlotTime,
                        command.EveningSlotTime,
                        command.GraceMinutes,
                        thresholds.Value,
                        command.ReminderOptOut));
                }
                else
                {
                    existing.Replace(
                        command.TimeZoneId,
                        command.MorningSlotTime,
                        command.EveningSlotTime,
                        command.GraceMinutes,
                        thresholds.Value,
                        command.ReminderOptOut);
                }

                await unitOfWork.SaveChangesAsync(ct);
                return Result.Success();
            },
            cancellationToken);

        return outcome.IsFailure
            ? outcome.Error
            : await reader.HandleAsync(command.UserId, cancellationToken);
    }
}
