using BpBastion.Domain.Analysis;
using BpBastion.Domain.Measurements;
using static BpBastion.Domain.Tests.Analysis.SessionBuilder;

namespace BpBastion.Domain.Tests.Analysis;

public class AnalysisValueObjectsTests
{
    [Theory]
    [InlineData("critical-threshold")]
    [InlineData("mlnet-spike")]
    [InlineData("a")]
    [InlineData("a1-b2")]
    public void DetectorId_LowercaseKebabCase_IsAccepted(string value)
    {
        new DetectorId(value).Value.ShouldBe(value);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("Upper")]
    [InlineData("-leading")]
    [InlineData("trailing-")]
    [InlineData("with space")]
    [InlineData("under_score")]
    [InlineData("colon:forbidden")] // ':' separates the dedup key parts
    public void DetectorId_Invalid_Throws(string value)
    {
        Should.Throw<ArgumentException>(() => new DetectorId(value));
    }

    [Fact]
    public void DetectorId_LengthLimitIsInclusive()
    {
        Should.NotThrow(() => new DetectorId(new string('a', DetectorId.MaxLength)));
        Should.Throw<ArgumentException>(() => new DetectorId(new string('a', DetectorId.MaxLength + 1)));
    }

    [Fact]
    public void DataWindow_EndBeforeStart_Throws()
    {
        Should.Throw<ArgumentException>(() => new DataWindow(new DateOnly(2026, 1, 2), new DateOnly(2026, 1, 1)));
        Should.NotThrow(() => new DataWindow(new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 1)));
    }

    [Fact]
    public void MinimumData_RejectsNegativeCountAndUnknownUnit()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new MinimumData(-1, DataUnit.Days));
        Should.Throw<ArgumentOutOfRangeException>(() => new MinimumData(1, (DataUnit)99));
    }

    [Fact]
    public void MinimumData_CountsInTheDeclaredUnit()
    {
        // 2 days, 3 sessions, 5 readings.
        var sessions = new List<SessionSnapshot>
        {
            Session(Start, Slot.Morning, (120, 80), (121, 80)),
            Session(Start, Slot.Evening, (120, 80)),
            Session(Start.AddDays(1), Slot.Morning, (120, 80), (120, 81)),
        };
        var context = Context(sessions);

        new MinimumData(0, DataUnit.Readings).AvailableIn(context).ShouldBe(5);
        new MinimumData(0, DataUnit.Sessions).AvailableIn(context).ShouldBe(3);
        new MinimumData(0, DataUnit.Days).AvailableIn(context).ShouldBe(2);
    }

    [Theory]
    [InlineData(3, true)]
    [InlineData(4, false)]
    public void MinimumData_IsMetBy_IsInclusive(int required, bool expected)
    {
        var sessions = new List<SessionSnapshot>
        {
            Session(Start, Slot.Morning, (120, 80)),
            Session(Start, Slot.Evening, (120, 80)),
            Session(Start.AddDays(1), Slot.Morning, (120, 80)),
        };

        new MinimumData(required, DataUnit.Sessions).IsMetBy(Context(sessions)).ShouldBe(expected);
    }

    [Fact]
    public void SessionSnapshot_AverageIsTheMeanOfItsReadings()
    {
        Session(Start, Slot.Morning, (120, 80), (130, 90)).Average.Systolic.ShouldBe(125m);
    }
}
