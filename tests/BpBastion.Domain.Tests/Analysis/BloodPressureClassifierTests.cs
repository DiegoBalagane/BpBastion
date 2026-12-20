using BpBastion.Domain.Analysis;
using BpBastion.Domain.Measurements;
using BpBastion.Domain.Settings;

namespace BpBastion.Domain.Tests.Analysis;

public class BloodPressureClassifierTests
{
    private static BloodPressureAverage Avg(int systolic, int diastolic) =>
        BloodPressureAverage.Of([TestData.Values(systolic, diastolic)]);

    // BR-5 with the default profile: Normal < 130 and < 80; Elevated >= 135 or >= 85; the rest Borderline.
    [Theory]
    [InlineData(129, 79, ReadingClassification.Normal)]
    [InlineData(130, 79, ReadingClassification.Borderline)] // systolic exactly at the normal limit
    [InlineData(129, 80, ReadingClassification.Borderline)] // diastolic exactly at the normal limit
    [InlineData(130, 80, ReadingClassification.Borderline)]
    [InlineData(134, 84, ReadingClassification.Borderline)] // last borderline values
    [InlineData(135, 79, ReadingClassification.Elevated)] // systolic alone is enough
    [InlineData(129, 85, ReadingClassification.Elevated)] // diastolic alone is enough
    [InlineData(135, 85, ReadingClassification.Elevated)]
    [InlineData(180, 110, ReadingClassification.Elevated)]
    [InlineData(90, 60, ReadingClassification.Normal)]
    public void Classify_DefaultThresholds_BoundaryValues(int systolic, int diastolic, ReadingClassification expected)
    {
        BloodPressureClassifier.Classify(Avg(systolic, diastolic), ThresholdProfile.Default).ShouldBe(expected);
    }

    [Fact]
    public void Classify_UsesTheExactDecimalAverage_NotARoundedOne()
    {
        // Mean systolic 129.5 < 130 is Normal; rounding to 130 would wrongly give Borderline.
        var average = BloodPressureAverage.Of([TestData.Values(129, 70), TestData.Values(130, 70)]);

        BloodPressureClassifier.Classify(average, ThresholdProfile.Default).ShouldBe(ReadingClassification.Normal);
    }

    [Fact]
    public void Classify_RespectsPerUserThresholds()
    {
        var strict = ThresholdProfile.Create(120, 75, 125, 80, 170, 105).Value;
        var average = Avg(127, 70);

        BloodPressureClassifier.Classify(average, ThresholdProfile.Default).ShouldBe(ReadingClassification.Normal);
        BloodPressureClassifier.Classify(average, strict).ShouldBe(ReadingClassification.Elevated);
    }

    [Fact]
    public void Classify_NormalEqualToElevatedThreshold_HasNoBorderlineBand()
    {
        var noBand = ThresholdProfile.Create(130, 80, 130, 80, 180, 110).Value;

        BloodPressureClassifier.Classify(Avg(129, 79), noBand).ShouldBe(ReadingClassification.Normal);
        BloodPressureClassifier.Classify(Avg(130, 79), noBand).ShouldBe(ReadingClassification.Elevated);
    }

    // BR-7: critical is checked per single reading, with >=.
    [Theory]
    [InlineData(179, 109, false)]
    [InlineData(180, 109, true)]
    [InlineData(179, 110, true)]
    [InlineData(180, 110, true)]
    [InlineData(120, 80, false)]
    public void IsCritical_DefaultThresholds_BoundaryValues(int systolic, int diastolic, bool expected)
    {
        BloodPressureClassifier.IsCritical(TestData.Bp(systolic, diastolic), ThresholdProfile.Default).ShouldBe(expected);
    }

    [Fact]
    public void IsCritical_RespectsPerUserThresholds()
    {
        var custom = ThresholdProfile.Create(130, 80, 135, 85, 160, 100).Value;

        BloodPressureClassifier.IsCritical(TestData.Bp(160, 90), custom).ShouldBeTrue();
        BloodPressureClassifier.IsCritical(TestData.Bp(159, 99), custom).ShouldBeFalse();
    }

    [Fact]
    public void NullArguments_Throw()
    {
        Should.Throw<ArgumentNullException>(() => BloodPressureClassifier.Classify(null!, ThresholdProfile.Default));
        Should.Throw<ArgumentNullException>(() => BloodPressureClassifier.Classify(Avg(120, 80), null!));
        Should.Throw<ArgumentNullException>(() => BloodPressureClassifier.IsCritical(null!, ThresholdProfile.Default));
        Should.Throw<ArgumentNullException>(() => BloodPressureClassifier.IsCritical(TestData.Bp(120, 80), null!));
    }
}
