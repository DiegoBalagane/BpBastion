using BpBastion.Application.Reminders;
using BpBastion.Contracts.Reminders;
using BpBastion.Infrastructure.Persistence;
using MassTransit;

namespace BpBastion.Infrastructure.Reminders;

/// <summary>
/// Inserts the <see cref="ReminderSent"/> rows and writes the <see cref="SlotReminderDue"/> messages to the bus outbox
/// in a single SaveChanges, hence one SQL transaction (ADR 0018, ADR 0024): a crash or restart leaves either both or
/// neither, so a reminder is neither lost nor duplicated. A concurrent scan that inserted the same slot first makes the
/// unique index throw; the whole batch rolls back and the next minute's scan re-evaluates.
/// </summary>
internal sealed class ReminderDispatcher(BpDbContext db, IPublishEndpoint publisher) : IReminderDispatcher
{
    public async Task<int> EnqueueAsync(IReadOnlyList<MissingSlot> slots, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(slots);
        if (slots.Count == 0)
        {
            return 0;
        }

        foreach (var slot in slots)
        {
            var id = Guid.CreateVersion7(nowUtc);
            db.Add(new ReminderSent
            {
                Id = id,
                UserId = slot.UserId.Value,
                LocalDate = slot.LocalDate,
                Slot = (byte)slot.Slot,
                DueAtUtc = slot.DeadlineUtc,
                CreatedAtUtc = nowUtc,
            });

            // Message id = reminder id: the consumer inbox drops a second copy.
            await publisher.Publish(
                new SlotReminderDue(id, slot.UserId.Value, slot.LocalDate, slot.Slot.ToString(), slot.DeadlineUtc),
                context => context.MessageId = id,
                cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();
        return slots.Count;
    }
}
