using BpBastion.Application.Privacy;
using BpBastion.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace BpBastion.Infrastructure.Persistence;

/// <summary>
/// GDPR erasure of every per-user table outside the identity store (docs/privacy.md lists them). Days cascade to sessions and readings;
/// the reading revisions kept by trigger (ADR 0017) are deleted explicitly.
/// Runs inside the caller's transaction.
/// </summary>
internal sealed class UserDataEraser(BpDbContext db) : IUserDataEraser
{
    public async Task EraseAsync(UserId userId, CancellationToken cancellationToken)
    {
        if (userId.IsEmpty)
        {
            throw new ArgumentException("User id must not be empty.", nameof(userId));
        }

        // Deleting readings fires trg_Reading_Revision, which files them as revisions; the revisions go last.
        await db.MeasurementDays.Where(d => d.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM bp.ReadingRevision WHERE UserId = {userId.Value}", cancellationToken);
        await db.Alerts.Where(a => a.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await db.UserSettings.Where(s => s.Id == userId).ExecuteDeleteAsync(cancellationToken); // thresholds cascade
        db.ChangeTracker.Clear();
    }
}
