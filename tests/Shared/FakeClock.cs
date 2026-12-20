namespace BpBastion.TestSupport;

/// <summary>Controllable <see cref="TimeProvider"/>; the only source of "now" in tests.</summary>
public sealed class FakeClock(DateTimeOffset now) : TimeProvider
{
    private DateTimeOffset _now = now;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}
