using BpBastion.Domain.Measurements;

namespace BpBastion.Domain.Tests.Measurements;

public class PulseAndNoteTests
{
    [Theory]
    [InlineData(30)]
    [InlineData(72)]
    [InlineData(220)]
    public void Pulse_InsideRange_Succeeds(int bpm)
    {
        Pulse.Create(bpm).Value.BeatsPerMinute.ShouldBe(bpm);
    }

    [Theory]
    [InlineData(29)]
    [InlineData(221)]
    [InlineData(0)]
    [InlineData(-5)]
    public void Pulse_OutsideRange_ReturnsError(int bpm)
    {
        Pulse.Create(bpm).Error.ShouldBe(MeasurementErrors.PulseOutOfRange);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \t\n")]
    public void Note_BlankOrNull_IsAbsent(string? text)
    {
        var result = ReadingNote.Create(text);

        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBeNull();
    }

    [Fact]
    public void Note_IsTrimmed()
    {
        ReadingNote.Create("  after coffee \n").Value!.Text.ShouldBe("after coffee");
    }

    [Fact]
    public void Note_AtMaxLength_Succeeds()
    {
        ReadingNote.Create(new string('a', ReadingNote.MaxLength)).Value!.Text.Length.ShouldBe(500);
    }

    [Fact]
    public void Note_OneOverMaxLength_ReturnsError()
    {
        ReadingNote.Create(new string('a', ReadingNote.MaxLength + 1)).Error.ShouldBe(MeasurementErrors.NoteTooLong);
    }

    [Fact]
    public void Note_PaddedToMoreThanMaxButTrimmedWithin_Succeeds()
    {
        // The limit applies to the stored (trimmed) text, not the raw input.
        var padded = "  " + new string('a', ReadingNote.MaxLength) + "  ";

        ReadingNote.Create(padded).IsSuccess.ShouldBeTrue();
    }
}
