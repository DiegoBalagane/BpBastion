namespace BpBastion.Domain.Measurements;

public readonly record struct MeasurementDayId(Guid Value)
{
    public static MeasurementDayId New(TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        return new MeasurementDayId(Guid.CreateVersion7(clock.GetUtcNow()));
    }

    public override string ToString() => Value.ToString();
}

public readonly record struct ReadingId(Guid Value)
{
    public static ReadingId New(TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        return new ReadingId(Guid.CreateVersion7(clock.GetUtcNow()));
    }

    public override string ToString() => Value.ToString();
}
