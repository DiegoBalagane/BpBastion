using BpBastion.Domain.Common;
using BpBastion.Domain.Measurements;
using BpBastion.Domain.Settings;

namespace BpBastion.Domain.Analysis;

/// <summary>Read-only snapshot of one session in the analysed window.</summary>
public sealed record SessionSnapshot(
    DateOnly LocalDate,
    Slot Slot,
    IReadOnlyList<BloodPressure> Readings,
    DateTimeOffset LastMeasuredAtUtc)
{
    public BloodPressureAverage Average => BloodPressureAverage.Of(Readings.Select(r => new ReadingValues(r)).ToList());
}

/// <summary>
/// Input of a detector: the user's sessions in the window (chronological), their thresholds and the evaluation instant.
/// Loaded through <see cref="IMeasurementHistory"/>; detectors never do I/O.
/// <see cref="HistoryTruncated"/> is true when the user has data older than the window, so a detector must not
/// treat the first session of the window as the start of anything.
/// </summary>
public sealed record DetectionContext(
    UserId UserId,
    IReadOnlyList<SessionSnapshot> Sessions,
    ThresholdProfile Thresholds,
    DateTimeOffset EvaluatedAtUtc,
    bool HistoryTruncated = false);
