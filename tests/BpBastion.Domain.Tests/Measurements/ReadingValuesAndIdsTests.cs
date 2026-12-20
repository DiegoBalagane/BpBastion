using BpBastion.Domain.Measurements;
using BpBastion.TestSupport;

namespace BpBastion.Domain.Tests.Measurements;

public class ReadingValuesAndIdsTests
{
    [Fact]
    public void ReadingValues_NullBloodPressure_Throws()
    {
        Should.Throw<ArgumentNullException>(() => new ReadingValues(null!));
    }

    [Fact]
    public void Ids_AreTimeOrderedVersion7Guids_FromTheClock()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));
        var first = ReadingId.New(clock);
        clock.Advance(TimeSpan.FromSeconds(5));
        var second = ReadingId.New(clock);

        first.Value.Version.ShouldBe(7);
        first.Value.CompareTo(second.Value).ShouldBeLessThan(0);
        MeasurementDayId.New(clock).Value.Version.ShouldBe(7);
    }

    [Fact]
    public void Ids_NullClock_Throws()
    {
        Should.Throw<ArgumentNullException>(() => ReadingId.New(null!));
        Should.Throw<ArgumentNullException>(() => MeasurementDayId.New(null!));
    }
}
