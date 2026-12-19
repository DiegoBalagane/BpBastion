using BpBastion.Domain.Common;

namespace BpBastion.Domain.Measurements;

/// <summary>
/// Optional free-text note attached to a reading. Never logged (may contain health information).
/// </summary>
public sealed record ReadingNote
{
    public const int MaxLength = 500;

    private ReadingNote(string text) => Text = text;

    public string Text { get; }

    /// <summary>
    /// Blank input means "no note" and yields a successful <c>null</c>.
    /// </summary>
    public static Result<ReadingNote?> Create(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return Result.Success<ReadingNote?>(null);
        }

        var trimmed = text.Trim();
        return trimmed.Length > MaxLength
            ? MeasurementErrors.NoteTooLong
            : new ReadingNote(trimmed);
    }
}
