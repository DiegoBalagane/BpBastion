using BpBastion.Domain.Common;
using BpBastion.Domain.Settings;

namespace BpBastion.Domain.Tests.Settings;

public class UserSettingsTests
{
    private static UserSettings New(bool optOut = false) => UserSettings.Create(
        TestData.User, "Europe/Warsaw", new TimeOnly(7, 0), new TimeOnly(20, 0), 120, ThresholdProfile.Default, optOut);

    [Fact]
    public void Create_KeepsEveryValue()
    {
        var s = New(optOut: true);

        s.Id.ShouldBe(TestData.User);
        s.TimeZoneId.ShouldBe("Europe/Warsaw");
        s.MorningSlotTime.ShouldBe(new TimeOnly(7, 0));
        s.EveningSlotTime.ShouldBe(new TimeOnly(20, 0));
        s.GraceMinutes.ShouldBe(120);
        s.Thresholds.ShouldBe(ThresholdProfile.Default);
        s.ReminderOptOut.ShouldBeTrue();
    }

    [Fact]
    public void Create_EmptyUser_Throws()
    {
        Should.Throw<ArgumentException>(() => UserSettings.Create(
            new UserId(Guid.Empty), "UTC", new TimeOnly(7, 0), new TimeOnly(20, 0), 0, ThresholdProfile.Default));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Create_BlankTimeZone_Throws(string zone)
    {
        Should.Throw<ArgumentException>(() => UserSettings.Create(
            TestData.User, zone, new TimeOnly(7, 0), new TimeOnly(20, 0), 0, ThresholdProfile.Default));
    }

    [Fact]
    public void Replace_OverwritesEveryField()
    {
        var s = New();
        var custom = ThresholdProfile.Create(120, 75, 125, 80, 170, 105).Value;

        s.Replace("UTC", new TimeOnly(6, 30), new TimeOnly(21, 0), 30, custom, reminderOptOut: true);

        s.TimeZoneId.ShouldBe("UTC");
        s.MorningSlotTime.ShouldBe(new TimeOnly(6, 30));
        s.EveningSlotTime.ShouldBe(new TimeOnly(21, 0));
        s.GraceMinutes.ShouldBe(30);
        s.Thresholds.ShouldBe(custom);
        s.ReminderOptOut.ShouldBeTrue();
    }
}
