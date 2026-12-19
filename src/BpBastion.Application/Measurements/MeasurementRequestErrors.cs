using BpBastion.Domain.Common;

namespace BpBastion.Application.Measurements;

/// <summary>
/// Boundary-validation errors raised by the use cases before the aggregate is touched (ADR 0005 taxonomy).
/// </summary>
public static class MeasurementRequestErrors
{
    public static readonly DateOnly EarliestDate = new(2000, 1, 1);

    public static readonly DateOnly LatestDate = new(2100, 12, 31);

    public static readonly Error DateOutOfRange = Error.Validation(
        "measurement.date_out_of_range",
        $"The date must be between {EarliestDate:yyyy-MM-dd} and {LatestDate:yyyy-MM-dd}.");

    internal static bool IsSupported(DateOnly date) => date >= EarliestDate && date <= LatestDate;
}
