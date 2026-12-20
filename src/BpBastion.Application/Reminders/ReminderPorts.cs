using BpBastion.Application.Settings;
using BpBastion.Domain.Common;
using BpBastion.Domain.Measurements;

namespace BpBastion.Application.Reminders;

/// <summary>A slot that is overdue (BR-12) and has neither a session nor a reminder yet.</summary>
public sealed record MissingSlot(UserId UserId, DateOnly LocalDate, Slot Slot, DateTimeOffset DeadlineUtc);

/// <summary>Tuning of the reminder scan (section <c>Reminders</c>), see ADR 0024.</summary>
public sealed class ReminderOptions
{
    public const string SectionName = "Reminders";

    /// <summary>
    /// A slot is reminded only while it is at most this long past its deadline: a reminder hours late (the Worker was
    /// down) is noise, not help. Default 12 h.
    /// </summary>
    public TimeSpan MaxOverdue { get; set; } = TimeSpan.FromHours(12);

    /// <summary>Upper bound of reminders queued per scan; the rest follows on the next minute.</summary>
    public int BatchSize { get; set; } = 1000;

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (MaxOverdue < TimeSpan.FromMinutes(1) || MaxOverdue > TimeSpan.FromDays(2))
        {
            errors.Add("Reminders:MaxOverdue must be between 1 minute and 2 days.");
        }

        if (BatchSize is < 1 or > 10_000)
        {
            errors.Add("Reminders:BatchSize must be between 1 and 10000.");
        }

        return errors;
    }
}

/// <summary>Set-based lookup of overdue slots for every user at once (<c>bp.usp_GetMissingSlots</c>, spec 5.7).</summary>
public interface IMissingSlotQuery
{
    /// <param name="asOfUtc">The evaluation instant, from <see cref="TimeProvider"/>.</param>
    /// <param name="defaults">Settings of users who never saved any (US-7).</param>
    Task<IReadOnlyList<MissingSlot>> FindAsync(
        DateTimeOffset asOfUtc,
        EffectiveUserSettings defaults,
        ReminderOptions options,
        CancellationToken cancellationToken);
}

/// <summary>
/// Records reminders and publishes <c>SlotReminderDue</c> through the transactional outbox, in ONE transaction:
/// either every row and message of a call exist or none does (NFR-REL).
/// </summary>
public interface IReminderDispatcher
{
    /// <returns>How many reminders were queued.</returns>
    Task<int> EnqueueAsync(IReadOnlyList<MissingSlot> slots, DateTimeOffset nowUtc, CancellationToken cancellationToken);
}

/// <summary>
/// SQL Server's <c>AT TIME ZONE</c> knows Windows zone names only, the application stores IANA ids (ADR 0003, 0024).
/// Keeps <c>bp.TimeZoneMap</c> in step with the zones users actually use.
/// </summary>
public interface ITimeZoneCatalog
{
    /// <summary>Maps every zone in use (plus <paramref name="defaultZoneId"/>) that is not mapped yet.</summary>
    /// <returns>Zone ids that could not be mapped; their users get no reminders until fixed.</returns>
    Task<IReadOnlyList<string>> EnsureMappedAsync(string defaultZoneId, CancellationToken cancellationToken);
}

/// <summary>Everything the reminder e-mail needs, read in one query. Personal data: never logged.</summary>
public sealed record ReminderRecipient(string Address, string Name, bool OptedOut, bool SlotHasSession);

public interface IReminderRecipientReader
{
    /// <summary>Null when the account no longer exists (erased user).</summary>
    Task<ReminderRecipient?> GetAsync(UserId userId, DateOnly localDate, Slot slot, CancellationToken cancellationToken);
}
