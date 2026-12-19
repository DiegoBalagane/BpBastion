using BpBastion.Domain.Common;
using BpBastion.Domain.Measurements;

namespace BpBastion.Application.Measurements;

internal static class ReadingValuesFactory
{
    /// <summary>Builds the validated value object from raw request numbers (BR-1, BR-2); first failure wins.</summary>
    public static Result<ReadingValues> Create(int systolic, int diastolic, int? pulse, string? note)
    {
        var bloodPressure = BloodPressure.Create(systolic, diastolic);
        if (bloodPressure.IsFailure)
        {
            return Result.Failure<ReadingValues>(bloodPressure.Error);
        }

        Pulse? pulseValue = null;
        if (pulse is { } beatsPerMinute)
        {
            var pulseResult = Pulse.Create(beatsPerMinute);
            if (pulseResult.IsFailure)
            {
                return Result.Failure<ReadingValues>(pulseResult.Error);
            }

            pulseValue = pulseResult.Value;
        }

        var noteResult = ReadingNote.Create(note);
        if (noteResult.IsFailure)
        {
            return Result.Failure<ReadingValues>(noteResult.Error);
        }

        return new ReadingValues(bloodPressure.Value, pulseValue, noteResult.Value);
    }
}
