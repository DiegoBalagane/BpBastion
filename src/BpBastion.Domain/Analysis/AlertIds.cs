namespace BpBastion.Domain.Analysis;

public readonly record struct AlertId(Guid Value)
{
    public static AlertId New(TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        return new AlertId(Guid.CreateVersion7(clock.GetUtcNow()));
    }

    public override string ToString() => Value.ToString();
}

public enum AlertStatus
{
    Open = 1,
    Acknowledged = 2,

    /// <summary>Withdrawn: a later analysis no longer finds what raised it (e.g. the reading was corrected).</summary>
    Superseded = 3,
}
