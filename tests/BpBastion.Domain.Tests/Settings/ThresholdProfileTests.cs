using BpBastion.Domain.Settings;

namespace BpBastion.Domain.Tests.Settings;

public class ThresholdProfileTests
{
    [Fact]
    public void Default_MatchesTheSpecValues()
    {
        var d = ThresholdProfile.Default;

        (d.NormalSystolicBelow, d.NormalDiastolicBelow).ShouldBe((130, 80));
        (d.ElevatedSystolicFrom, d.ElevatedDiastolicFrom).ShouldBe((135, 85));
        (d.CriticalSystolicFrom, d.CriticalDiastolicFrom).ShouldBe((180, 110));
    }

    [Fact]
    public void Create_MapsEveryArgumentToItsOwnProperty()
    {
        var p = ThresholdProfile.Create(131, 81, 136, 86, 181, 111).Value;

        p.NormalSystolicBelow.ShouldBe(131);
        p.NormalDiastolicBelow.ShouldBe(81);
        p.ElevatedSystolicFrom.ShouldBe(136);
        p.ElevatedDiastolicFrom.ShouldBe(86);
        p.CriticalSystolicFrom.ShouldBe(181);
        p.CriticalDiastolicFrom.ShouldBe(111);
    }

    [Theory]
    [InlineData(100, 60, 100, 60, 160, 100)] // every lower safe bound at once
    [InlineData(140, 90, 160, 100, 200, 120)] // every upper safe bound at once
    [InlineData(130, 80, 130, 80, 180, 110)] // normal == elevated: no borderline band is allowed
    public void Create_SafeBoundsAndEqualNormalElevated_AreAccepted(int ns, int nd, int es, int ed, int cs, int cd)
    {
        ThresholdProfile.Create(ns, nd, es, ed, cs, cd).IsSuccess.ShouldBeTrue();
    }

    [Theory]
    [InlineData(59, 80, 135, 85, 180, 110)] // systolic below the plausible range (BR-1)
    [InlineData(130, 80, 135, 85, 261, 110)] // systolic above it
    [InlineData(130, 29, 135, 85, 180, 110)] // diastolic below
    [InlineData(130, 80, 135, 85, 180, 161)] // diastolic above
    public void Create_OutsidePlausibleRanges_ReturnsOutOfRange(int ns, int nd, int es, int ed, int cs, int cd)
    {
        ThresholdProfile.Create(ns, nd, es, ed, cs, cd).Error.ShouldBe(ThresholdErrors.OutOfRange);
    }

    [Theory]
    [InlineData(136, 80, 135, 85, 180, 110)] // normal systolic above elevated
    [InlineData(130, 86, 135, 85, 180, 110)] // normal diastolic above elevated
    [InlineData(130, 80, 180, 85, 180, 110)] // elevated systolic equal to critical (strict <)
    [InlineData(130, 80, 135, 110, 180, 110)] // elevated diastolic equal to critical
    public void Create_NotOrdered_ReturnsNotOrdered(int ns, int nd, int es, int ed, int cs, int cd)
    {
        ThresholdProfile.Create(ns, nd, es, ed, cs, cd).Error.ShouldBe(ThresholdErrors.NotOrdered);
    }

    [Theory]
    [InlineData(99, 80, 135, 85, 180, 110)] // normal systolic just under its safe minimum
    [InlineData(141, 80, 150, 85, 180, 110)] // just over its safe maximum
    [InlineData(130, 59, 135, 85, 180, 110)]
    [InlineData(130, 91, 135, 95, 180, 110)]
    [InlineData(130, 80, 161, 85, 180, 110)] // elevated systolic over its maximum
    [InlineData(130, 80, 135, 101, 180, 110)] // elevated diastolic over its maximum
    [InlineData(130, 80, 135, 85, 159, 110)] // critical systolic under its minimum
    [InlineData(130, 80, 135, 85, 201, 110)] // critical systolic over its maximum
    [InlineData(130, 80, 135, 85, 180, 99)] // critical diastolic under its minimum
    [InlineData(130, 80, 135, 85, 180, 121)] // critical diastolic over its maximum
    public void Create_OrderedButOutsideSafeBounds_ReturnsOutsideSafeBounds(int ns, int nd, int es, int ed, int cs, int cd)
    {
        ThresholdProfile.Create(ns, nd, es, ed, cs, cd).Error.ShouldBe(ThresholdErrors.OutsideSafeBounds);
    }

    [Fact]
    public void BoundsDescription_MentionsTheCriticalRange()
    {
        ThresholdProfile.Bounds.Describe().ShouldContain("160–200/100–120");
    }
}
