using BpBastion.Application.Measurements;
using BpBastion.Domain.Common;

namespace BpBastion.Application.Statistics;

/// <summary>Boundary validation of the <c>from</c>/<c>to</c> range shared by the read endpoints (ADR 0005 taxonomy).</summary>
public static class StatsErrors
{
    public static readonly Error DateOutOfRange = Error.Validation(
        "stats.date_out_of_range",
        $"Dates must be between {MeasurementRequestErrors.EarliestDate:yyyy-MM-dd} and {MeasurementRequestErrors.LatestDate:yyyy-MM-dd}.");

    public static readonly Error RangeInverted = Error.Validation(
        "stats.range_inverted",
        "The 'from' date must not be after the 'to' date.");

    public static Error RangeTooLong(int maxDays) => Error.Validation(
        "stats.range_too_long",
        $"The range must not exceed {maxDays} days.");

    internal static Error? Validate(DateOnly from, DateOnly to, StatsLimits limits)
    {
        if (from < MeasurementRequestErrors.EarliestDate || to > MeasurementRequestErrors.LatestDate
            || to < MeasurementRequestErrors.EarliestDate || from > MeasurementRequestErrors.LatestDate)
        {
            return DateOutOfRange;
        }

        if (from > to)
        {
            return RangeInverted;
        }

        // Inclusive length of the range.
        return to.DayNumber - from.DayNumber + 1 > limits.MaxRangeDays ? RangeTooLong(limits.MaxRangeDays) : null;
    }
}
