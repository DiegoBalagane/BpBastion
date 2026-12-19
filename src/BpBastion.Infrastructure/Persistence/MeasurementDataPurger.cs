using BpBastion.Application.Measurements;
using BpBastion.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace BpBastion.Infrastructure.Persistence;

internal sealed class MeasurementDataPurger(BpDbContext db) : IMeasurementDataPurger
{
    // One set-based DELETE scoped to the user; sessions and readings go with it through the cascading foreign keys.
    // Removed readings remain in the temporal history table (bp.ReadingHistory) by design.
    public async Task<int> DeleteAllAsync(UserId userId, CancellationToken cancellationToken)
    {
        var deleted = await db.MeasurementDays
            .Where(d => d.UserId == userId)
            .ExecuteDeleteAsync(cancellationToken);
        db.ChangeTracker.Clear();
        return deleted;
    }
}
