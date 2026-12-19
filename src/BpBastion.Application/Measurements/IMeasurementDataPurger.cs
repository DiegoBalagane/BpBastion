using BpBastion.Domain.Common;

namespace BpBastion.Application.Measurements;

/// <summary>Bulk removal of one user's measurements (dev seeding now; RODO erasure later).</summary>
public interface IMeasurementDataPurger
{
    /// <summary>Deletes every day (with its sessions and readings) of the user; returns the number of days removed.</summary>
    Task<int> DeleteAllAsync(UserId userId, CancellationToken cancellationToken);
}
