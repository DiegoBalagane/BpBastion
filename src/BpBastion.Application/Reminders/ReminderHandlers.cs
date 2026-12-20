using BpBastion.Application.Notifications;
using BpBastion.Application.Settings;
using BpBastion.Domain.Common;
using BpBastion.Domain.Measurements;

namespace BpBastion.Application.Reminders;

public sealed record DispatchResult(int Queued, IReadOnlyList<string> UnmappedZones);

/// <summary>
/// One scan of the minute job (spec 5.4.C): make sure every zone in use is mapped, find the overdue slots of all users
/// in one set-based call, queue a reminder for each. The clock is <see cref="TimeProvider"/> so a test can fix it.
/// </summary>
public sealed class DispatchSlotRemindersHandler(
    TimeProvider clock,
    ITimeZoneCatalog zones,
    IMissingSlotQuery query,
    IReminderDispatcher dispatcher,
    ReminderOptions options)
{
    public async Task<DispatchResult> HandleAsync(CancellationToken cancellationToken)
    {
        var defaults = EffectiveUserSettings.Default;
        var unmapped = await zones.EnsureMappedAsync(defaults.TimeZoneId, cancellationToken);

        var now = clock.GetUtcNow();
        var slots = await query.FindAsync(now, defaults, options, cancellationToken);
        var queued = slots.Count == 0 ? 0 : await dispatcher.EnqueueAsync(slots, now, cancellationToken);
        return new DispatchResult(queued, unmapped);
    }
}

public enum ReminderOutcome
{
    Sent,

    /// <summary>The account is gone (erased user): nothing to send, never retry.</summary>
    SkippedMissing,

    /// <summary>The user opted out after the reminder was queued.</summary>
    SkippedOptedOut,

    /// <summary>The user recorded the slot after the reminder was queued: it would be stale.</summary>
    SkippedMeasured,
}

/// <summary>Consumer use case: re-check the facts at delivery time, render the Polish e-mail, send it.</summary>
public sealed class SendReminderHandler(IReminderRecipientReader reader, INotificationSender sender)
{
    public async Task<ReminderOutcome> HandleAsync(UserId userId, DateOnly localDate, Slot slot, CancellationToken cancellationToken)
    {
        var recipient = await reader.GetAsync(userId, localDate, slot, cancellationToken);
        if (recipient is null)
        {
            return ReminderOutcome.SkippedMissing;
        }

        if (recipient.OptedOut)
        {
            return ReminderOutcome.SkippedOptedOut;
        }

        if (recipient.SlotHasSession)
        {
            return ReminderOutcome.SkippedMeasured;
        }

        await sender.SendAsync(ReminderEmailTemplate.Render(recipient, localDate, slot), cancellationToken);
        return ReminderOutcome.Sent;
    }
}
