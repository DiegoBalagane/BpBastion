using BpBastion.Domain.Measurements;

namespace BpBastion.Domain.Tests.Measurements;

public class BloodPressureAverageTests
{
    [Fact]
    public void Of_ComputesExactDecimalMeans()
    {
        var average = BloodPressureAverage.Of([TestData.Values(120, 80), TestData.Values(131, 85)]);

        average.Systolic.ShouldBe(125.5m);
        average.Diastolic.ShouldBe(82.5m);
        average.ReadingCount.ShouldBe(2);
    }

    [Fact]
    public void Of_DoesNotRoundThirds()
    {
        var average = BloodPressureAverage.Of([TestData.Values(120, 80), TestData.Values(120, 80), TestData.Values(121, 81)]);

        average.Systolic.ShouldBe(361m / 3m);
    }

    [Fact]
    public void Of_PulsePressureIsMeanSystolicMinusMeanDiastolic()
    {
        var average = BloodPressureAverage.Of([TestData.Values(140, 90), TestData.Values(130, 70)]);

        average.PulsePressure.ShouldBe(135m - 80m);
    }

    [Fact]
    public void Of_PulseAveragesOnlyReadingsThatHaveOne()
    {
        var average = BloodPressureAverage.Of(
            [TestData.Values(120, 80, pulse: 60), TestData.Values(120, 80), TestData.Values(120, 80, pulse: 80)]);

        average.Pulse.ShouldBe(70m);
    }

    [Fact]
    public void Of_NoPulseAtAll_PulseIsNull()
    {
        BloodPressureAverage.Of([TestData.Values(120, 80)]).Pulse.ShouldBeNull();
    }

    [Fact]
    public void Of_Empty_Throws()
    {
        Should.Throw<ArgumentException>(() => BloodPressureAverage.Of([]));
    }
}
