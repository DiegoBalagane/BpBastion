using BpBastion.Domain.Common;
using BpBastion.Domain.Measurements;

namespace BpBastion.Domain.Tests;

internal static class TestData
{
    public static readonly UserId User = new(Guid.Parse("11111111-1111-1111-1111-111111111111"));

    public static readonly UserId OtherUser = new(Guid.Parse("22222222-2222-2222-2222-222222222222"));

    // UTC+2 without DST: keeps day-boundary tests independent of the host's tz database.
    public static readonly TimeZoneInfo Plus2 =
        TimeZoneInfo.CreateCustomTimeZone("test-plus-2", TimeSpan.FromHours(2), "UTC+2", "UTC+2");

    public static BloodPressure Bp(int systolic, int diastolic) =>
        BloodPressure.Create(systolic, diastolic).Value;

    public static ReadingValues Values(int systolic, int diastolic, int? pulse = null, string? note = null) =>
        new(
            Bp(systolic, diastolic),
            pulse is null ? null : Pulse.Create(pulse.Value).Value,
            note is null ? null : ReadingNote.Create(note).Value);
}
