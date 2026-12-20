using System.Text.RegularExpressions;
using BpBastion.Domain.Common;

namespace BpBastion.Application.Settings;

public static class SettingsErrors
{
    public const int MaxGraceMinutes = 480;

    public static readonly Error InvalidTimeZone = Error.Validation(
        "settings.invalid_time_zone", "The time zone must be a known IANA identifier such as Europe/Warsaw.");

    public static readonly Error InvalidSlotTimes = Error.Validation(
        "settings.invalid_slot_times",
        "Slot times must be whole minutes and the morning slot must be earlier than the evening slot.");

    public static readonly Error InvalidGrace = Error.Validation(
        "settings.invalid_grace", $"The grace period must be 0–{MaxGraceMinutes} minutes.");
}

internal static partial class TimeZoneIds
{
    // IANA ids only: letters, digits and _ + - / ; this also rejects Windows display names and path tricks.
    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_+\\-]*(/[A-Za-z0-9_+\\-]+){0,2}$")]
    private static partial Regex IanaShape();

    public static bool IsValid(string? id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 64 || !IanaShape().IsMatch(id))
        {
            return false;
        }

        try
        {
            _ = TimeZoneInfo.FindSystemTimeZoneById(id);
            return true;
        }
        catch (TimeZoneNotFoundException)
        {
            return false;
        }
        catch (InvalidTimeZoneException)
        {
            return false;
        }
    }
}
