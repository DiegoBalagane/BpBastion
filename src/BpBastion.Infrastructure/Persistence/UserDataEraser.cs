using BpBastion.Application.Privacy;
using BpBastion.Application.Reports;
using BpBastion.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace BpBastion.Infrastructure.Persistence;

/// <summary>
/// GDPR erasure of every per-user table outside the identity store (docs/privacy.md lists them). Days cascade to sessions and readings;
/// the reading revisions kept by trigger (ADR 0017) are deleted explicitly.
/// Runs inside the caller's transaction.
/// </summary>
internal sealed class UserDataEraser(BpDbContext db, IReportStorage reportFiles) : IUserDataEraser
{
    public async Task EraseAsync(UserId userId, CancellationToken cancellationToken)
    {
        if (userId.IsEmpty)
        {
            throw new ArgumentException("User id must not be empty.", nameof(userId));
        }

        // Report files (PDFs and data snapshots) first: they are derived and can be regenerated, so losing them to a
        // failed database step is harmless, while leaving them behind after a successful erasure would not be.
        await reportFiles.DeleteAllForUserAsync(userId, cancellationToken);

        // Deleting readings fires trg_Reading_Revision, which files them as revisions; the revisions go last.
        await db.MeasurementDays.Where(d => d.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM bp.ReadingRevision WHERE UserId = {userId.Value}", cancellationToken);
        await db.Alerts.Where(a => a.UserId == userId).ExecuteDeleteAsync(cancellationToken);

        // Reminder idempotency keys (ADR 0024): date and slot only, but they tie a user to their missed slots.
        await db.Reminders.Where(r => r.UserId == userId.Value).ExecuteDeleteAsync(cancellationToken);

        // Report saga rows (ADR 0022), in any state. A saga still running finds no row for its next message and
        // discards it; its pending timeout is discarded the same way.
        await db.ReportSagas.Where(s => s.UserId == userId.Value).ExecuteDeleteAsync(cancellationToken);

        // Undelivered integration events about the user (ADR 0018): every contract carries the owner's id in its JSON
        // body (the envelope formatting may vary, so match the id alone). Delivered rows are already gone; messages
        // already in RabbitMQ are out of reach here.
        var ownerPattern = $"%{userId.Value:D}%";
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM bp.OutboxMessage WHERE Body LIKE {ownerPattern}", cancellationToken);
        await db.UserSettings.Where(s => s.Id == userId).ExecuteDeleteAsync(cancellationToken); // thresholds cascade
        db.ChangeTracker.Clear();
    }
}
