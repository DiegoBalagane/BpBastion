using BpBastion.Domain.Common;

namespace BpBastion.Domain.Measurements;

/// <summary>
/// Heart rate in beats per minute. Valid by construction (BR-1).
/// </summary>
public sealed record Pulse
{
    private Pulse(int beatsPerMinute) => BeatsPerMinute = beatsPerMinute;

    public int BeatsPerMinute { get; }

    public static Result<Pulse> Create(int beatsPerMinute) =>
        beatsPerMinute is < PlausibleRanges.PulseMin or > PlausibleRanges.PulseMax
            ? MeasurementErrors.PulseOutOfRange
            : new Pulse(beatsPerMinute);
}
