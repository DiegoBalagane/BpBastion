using BpBastion.Domain.Common;

namespace BpBastion.Application.Retention;

/// <summary>Section "Retention" of the Worker: how long derived per-user data is kept (ADR 0038). 0 keeps it forever.</summary>
public sealed class RetentionOptions
{
    public const string SectionName = "Retention";

    /// <summary>A week is far beyond <c>Reminders:MaxOverdue</c>, so a deleted row cannot make a reminder repeat.</summary>
    public const int MinimumReminderSentDays = 7;

    private const int MaximumDays = 3650;

    /// <summary>Days after a report finished (completed or failed) until its files and its row are deleted.</summary>
    public int ReportDays { get; set; } = 90;

    /// <summary>Days after a slot reminder was queued until its <c>bp.ReminderSent</c> row is deleted.</summary>
    public int ReminderSentDays { get; set; } = 30;

    /// <summary>Hour of the day (UTC) at which the Worker applies the retention.</summary>
    public int HourUtc { get; set; } = 2;

    /// <summary>Reports deleted per database round trip.</summary>
    public int BatchSize { get; set; } = 200;

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (ReportDays is < 0 or > MaximumDays)
        {
            errors.Add($"Retention:ReportDays must be 0 (keep) or 1-{MaximumDays}.");
        }

        if (ReminderSentDays != 0 && ReminderSentDays is < MinimumReminderSentDays or > MaximumDays)
        {
            errors.Add($"Retention:ReminderSentDays must be 0 (keep) or {MinimumReminderSentDays}-{MaximumDays}.");
        }

        if (HourUtc is < 0 or > 23)
        {
            errors.Add("Retention:HourUtc must be 0-23.");
        }

        if (BatchSize is < 1 or > 1000)
        {
            errors.Add("Retention:BatchSize must be 1-1000.");
        }

        return errors;
    }
}

public sealed record ExpiredReport(Guid ReportId, UserId UserId);

public interface IRetentionStore
{
    /// <summary>Finished reports (completed or failed) last changed before <paramref name="cutoff"/>, oldest first.</summary>
    Task<IReadOnlyList<ExpiredReport>> FindExpiredReportsAsync(DateTimeOffset cutoff, int limit, CancellationToken cancellationToken);

    /// <summary>Deletes the rows of these reports and returns how many were deleted.</summary>
    Task<int> DeleteReportsAsync(IReadOnlyList<Guid> reportIds, CancellationToken cancellationToken);

    /// <summary>Deletes the reminder keys created before <paramref name="cutoff"/> and returns how many.</summary>
    Task<int> DeleteRemindersSentBeforeAsync(DateTimeOffset cutoff, CancellationToken cancellationToken);
}
