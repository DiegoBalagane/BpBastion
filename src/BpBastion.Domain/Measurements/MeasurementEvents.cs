using BpBastion.Domain.Common;

namespace BpBastion.Domain.Measurements;

/// <summary>A reading was added to a session.</summary>
public sealed record ReadingRecorded(
    UserId UserId,
    MeasurementDayId DayId,
    DateOnly LocalDate,
    ReadingId ReadingId,
    Slot Slot,
    BloodPressureAverage SessionAverage,
    DateTimeOffset MeasuredAtUtc,
    bool IsBackfilled) : IDomainEvent;

/// <summary>BR-14: a reading's values were corrected; analysis must be recomputed.</summary>
public sealed record ReadingCorrected(
    UserId UserId,
    MeasurementDayId DayId,
    DateOnly LocalDate,
    ReadingId ReadingId,
    Slot Slot,
    BloodPressureAverage SessionAverage) : IDomainEvent;

/// <summary>BR-14: a reading was removed. <see cref="SessionAverage"/> is <c>null</c> when the session became empty and was dropped.</summary>
public sealed record ReadingRemoved(
    UserId UserId,
    MeasurementDayId DayId,
    DateOnly LocalDate,
    ReadingId ReadingId,
    Slot Slot,
    BloodPressureAverage? SessionAverage) : IDomainEvent;
