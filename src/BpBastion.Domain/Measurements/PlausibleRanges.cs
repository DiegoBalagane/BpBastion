namespace BpBastion.Domain.Measurements;

/// <summary>
/// BR-1: plausible values in mmHg / beats per minute (inclusive). Values outside are rejected.
/// Single place to adjust the domain constants.
/// </summary>
public static class PlausibleRanges
{
    public const int SystolicMin = 60;
    public const int SystolicMax = 260;
    public const int DiastolicMin = 30;
    public const int DiastolicMax = 160;
    public const int PulseMin = 30;
    public const int PulseMax = 220;
}
