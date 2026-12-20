using BpBastion.Domain.Measurements;

namespace BpBastion.Domain.Tests.Measurements;

public class BloodPressureTests
{
    [Theory]
    [InlineData(60, 30)] // both at their lower plausible bound (BR-1)
    [InlineData(260, 160)] // both at their upper plausible bound
    [InlineData(120, 80)]
    [InlineData(61, 60)] // smallest allowed gap: systolic exactly one above diastolic (BR-2)
    public void Create_ValuesInsideRanges_Succeeds(int systolic, int diastolic)
    {
        var result = BloodPressure.Create(systolic, diastolic);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Systolic.ShouldBe(systolic);
        result.Value.Diastolic.ShouldBe(diastolic);
    }

    [Theory]
    [InlineData(59, 40)]
    [InlineData(261, 80)]
    [InlineData(0, 40)]
    [InlineData(-120, 80)]
    public void Create_SystolicOutsideRange_ReturnsSystolicError(int systolic, int diastolic)
    {
        var result = BloodPressure.Create(systolic, diastolic);

        result.IsFailure.ShouldBeTrue();
        result.Error.ShouldBe(MeasurementErrors.SystolicOutOfRange);
    }

    [Theory]
    [InlineData(120, 29)]
    [InlineData(250, 161)]
    [InlineData(120, 0)]
    public void Create_DiastolicOutsideRange_ReturnsDiastolicError(int systolic, int diastolic)
    {
        var result = BloodPressure.Create(systolic, diastolic);

        result.IsFailure.ShouldBeTrue();
        result.Error.ShouldBe(MeasurementErrors.DiastolicOutOfRange);
    }

    [Theory]
    [InlineData(80, 80)] // equal is rejected: BR-2 is strict
    [InlineData(80, 81)]
    [InlineData(100, 160)]
    public void Create_SystolicNotAboveDiastolic_ReturnsOrderingError(int systolic, int diastolic)
    {
        var result = BloodPressure.Create(systolic, diastolic);

        result.IsFailure.ShouldBeTrue();
        result.Error.ShouldBe(MeasurementErrors.SystolicNotAboveDiastolic);
    }

    [Fact]
    public void Create_BothValuesOutOfRange_ReportsSystolicFirst()
    {
        BloodPressure.Create(300, 10).Error.ShouldBe(MeasurementErrors.SystolicOutOfRange);
    }

    [Theory]
    [InlineData(120, 80, 40)]
    [InlineData(61, 60, 1)]
    [InlineData(260, 30, 230)]
    public void PulsePressure_IsSystolicMinusDiastolic(int systolic, int diastolic, int expected)
    {
        TestData.Bp(systolic, diastolic).PulsePressure.ShouldBe(expected);
    }
}
