using BpBastion.Domain.Common;

namespace BpBastion.Domain.Measurements;

/// <summary>
/// Stable error codes of the Measurements context (ADR 0005). Codes are a public contract: never rename.
/// </summary>
public static class MeasurementErrors
{
    public static readonly Error SystolicOutOfRange = Error.Validation(
        "measurement.systolic_out_of_range",
        $"Systolic pressure must be between {PlausibleRanges.SystolicMin} and {PlausibleRanges.SystolicMax} mmHg.");

    public static readonly Error DiastolicOutOfRange = Error.Validation(
        "measurement.diastolic_out_of_range",
        $"Diastolic pressure must be between {PlausibleRanges.DiastolicMin} and {PlausibleRanges.DiastolicMax} mmHg.");

    public static readonly Error SystolicNotAboveDiastolic = Error.Validation(
        "measurement.systolic_not_above_diastolic",
        "Systolic pressure must be greater than diastolic pressure.");

    public static readonly Error PulseOutOfRange = Error.Validation(
        "measurement.pulse_out_of_range",
        $"Pulse must be between {PlausibleRanges.PulseMin} and {PlausibleRanges.PulseMax} bpm.");

    public static readonly Error NoteTooLong = Error.Validation(
        "measurement.note_too_long",
        $"Note must be at most {ReadingNote.MaxLength} characters.");

    public static readonly Error InvalidSlot = Error.Validation(
        "measurement.invalid_slot",
        "Slot is not a known measurement slot.");

    public static readonly Error ReadingInFuture = Error.Validation(
        "measurement.reading_in_future",
        "A reading cannot be measured in the future.");

    public static readonly Error ReadingOutsideDay = Error.Validation(
        "measurement.reading_outside_day",
        "The measurement time does not fall on the measurement day in the user's time zone.");

    public static readonly Error SessionFull = Error.Conflict(
        "measurement.session_full",
        $"A session holds at most {MeasurementSession.MaxReadings} readings.");

    public static readonly Error ReadingNotFound = Error.NotFound(
        "measurement.reading_not_found",
        "The reading does not exist in this measurement day.");
}
