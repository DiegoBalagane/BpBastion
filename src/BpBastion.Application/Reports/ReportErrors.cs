using BpBastion.Application.Measurements;
using BpBastion.Domain.Common;

namespace BpBastion.Application.Reports;

/// <summary>Stable error codes of the reports context (ADR 0005 taxonomy).</summary>
public static class ReportErrors
{
    public static readonly Error NotFound = Error.NotFound("reports.not_found", "The report was not found.");

    public static readonly Error InvalidId = Error.Validation("reports.invalid_id", "The report id must not be empty.");

    public static readonly Error IdConflict = Error.Conflict(
        "reports.id_conflict",
        "The report id is already used by a different request.");

    public static readonly Error NotReady = Error.Conflict(
        "reports.not_ready",
        "The report file is not available yet.");

    public static readonly Error FileMissing = Error.NotFound(
        "reports.file_missing",
        "The report file is no longer available.");

    public static readonly Error DateOutOfRange = Error.Validation(
        "reports.date_out_of_range",
        $"Dates must be between {MeasurementRequestErrors.EarliestDate:yyyy-MM-dd} and {MeasurementRequestErrors.LatestDate:yyyy-MM-dd}.");

    public static readonly Error RangeInverted = Error.Validation(
        "reports.range_inverted",
        "The 'from' date must not be after the 'to' date.");

    public static Error RangeTooLong(int maxDays) => Error.Validation(
        "reports.range_too_long",
        $"The range must not exceed {maxDays} days.");

    internal static Error? ValidateRange(DateOnly from, DateOnly to, ReportLimits limits)
    {
        if (from < MeasurementRequestErrors.EarliestDate || from > MeasurementRequestErrors.LatestDate
            || to < MeasurementRequestErrors.EarliestDate || to > MeasurementRequestErrors.LatestDate)
        {
            return DateOutOfRange;
        }

        if (from > to)
        {
            return RangeInverted;
        }

        return to.DayNumber - from.DayNumber + 1 > limits.MaxRangeDays ? RangeTooLong(limits.MaxRangeDays) : null;
    }
}
