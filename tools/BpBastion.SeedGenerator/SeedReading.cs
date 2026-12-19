using BpBastion.Domain.Measurements;

namespace BpBastion.SeedGenerator;

/// <summary>One synthetic reading, positioned by the user's local date, slot and wall-clock time.</summary>
public sealed record SeedReading(
    DateOnly Date,
    Slot Slot,
    TimeOnly LocalTime,
    int Systolic,
    int Diastolic,
    int Pulse);
