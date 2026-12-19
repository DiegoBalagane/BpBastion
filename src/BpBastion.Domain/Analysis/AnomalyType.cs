namespace BpBastion.Domain.Analysis;

/// <summary>Kind of anomaly, one per detector family in spec 3.3.</summary>
public enum AnomalyType
{
    CriticalReading = 1,
    ElevatedStreak = 2,
    JumpVsBaseline = 3,
    MissingSlot = 4,
    Spike = 5,
    ChangePoint = 6,
}
