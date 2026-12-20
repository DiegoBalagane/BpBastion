namespace BpBastion.Infrastructure.Reminders;

/// <summary>
/// Row of <c>bp.ReminderSent</c>: the idempotency key of a slot reminder (ADR 0024). The unique index on
/// (UserId, LocalDate, Slot) guarantees at most one reminder per slot; the row is written in the same transaction
/// as the <c>SlotReminderDue</c> outbox message. Holds no health data.
/// </summary>
public sealed class ReminderSent
{
    /// <summary>Guid v7; also the message id of <c>SlotReminderDue</c>.</summary>
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public DateOnly LocalDate { get; set; }

    /// <summary><see cref="BpBastion.Domain.Measurements.Slot"/> as stored for sessions (1 morning, 2 evening).</summary>
    public byte Slot { get; set; }

    /// <summary>When the slot became overdue (slot time + grace).</summary>
    public DateTimeOffset DueAtUtc { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }
}

/// <summary>Row of <c>bp.TimeZoneMap</c>: IANA id to the Windows zone name that <c>AT TIME ZONE</c> understands (ADR 0024).</summary>
public sealed class TimeZoneMapEntry
{
    public string IanaId { get; set; } = string.Empty;

    public string WindowsId { get; set; } = string.Empty;
}
