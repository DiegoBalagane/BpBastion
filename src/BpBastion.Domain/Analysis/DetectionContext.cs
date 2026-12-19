using BpBastion.Domain.Common;
using BpBastion.Domain.Measurements;
using BpBastion.Domain.Settings;

namespace BpBastion.Domain.Analysis;

/// <summary>Read-only snapshot of one session in the analysed window.</summary>
public sealed record SessionSnapshot(DateOnly LocalDate, Slot Slot, IReadOnlyList<BloodPressure> Readings)
{
    public BloodPressureAverage Average => BloodPressureAverage.Of(Readings.Select(r => new ReadingValues(r)).ToList());
}

/// <summary>
/// Input of a detector: the user's sessions in the window (chronological), their thresholds and the evaluation instant.
/// Loaded by Application through a read port; detectors never do I/O.
/// </summary>
public sealed record DetectionContext(
    UserId UserId,
    IReadOnlyList<SessionSnapshot> Sessions,
    ThresholdProfile Thresholds,
    DateTimeOffset EvaluatedAtUtc);
