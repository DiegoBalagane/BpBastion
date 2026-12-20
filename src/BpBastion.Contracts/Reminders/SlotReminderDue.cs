namespace BpBastion.Contracts.Reminders;

/// <summary>
/// Integration event: a measurement slot is overdue (BR-12) and the user has no session for it, so a reminder is due
/// (spec 5.4.C, US-6). Published once per (user, local date, slot) in the same transaction that stores the
/// <c>bp.ReminderSent</c> row; the message id equals <see cref="ReminderId"/>.
/// </summary>
/// <remarks>Ids, a date and the slot name only, no health data; additive versioning only (ADR 0019).</remarks>
/// <param name="ReminderId">Id of the <c>bp.ReminderSent</c> row (Guid v7).</param>
/// <param name="UserId">The user to remind.</param>
/// <param name="LocalDate">The user's local day of the slot (BR-12).</param>
/// <param name="Slot"><c>Morning</c> or <c>Evening</c>.</param>
/// <param name="DueAtUtc">When the slot became overdue (slot time + grace) as a UTC instant.</param>
public sealed record SlotReminderDue(
    Guid ReminderId,
    Guid UserId,
    DateOnly LocalDate,
    string Slot,
    DateTimeOffset DueAtUtc);
