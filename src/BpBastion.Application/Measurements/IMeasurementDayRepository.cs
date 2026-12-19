using BpBastion.Domain.Common;
using BpBastion.Domain.Measurements;

namespace BpBastion.Application.Measurements;

/// <summary>
/// Write-side access to the <see cref="MeasurementDay"/> aggregate. Persisting goes through <c>IUnitOfWork</c>.
/// </summary>
public interface IMeasurementDayRepository
{
    /// <summary>Loads the tracked aggregate with sessions and readings in a single query, or <c>null</c>.</summary>
    Task<MeasurementDay?> GetByUserAndDateAsync(UserId userId, DateOnly localDate, CancellationToken cancellationToken);

    /// <summary>
    /// Loads the tracked aggregate that contains the reading, scoped to the owner: another user's reading
    /// yields <c>null</c>, indistinguishable from a missing one (no existence leak).
    /// </summary>
    Task<MeasurementDay?> GetByUserAndReadingIdAsync(UserId userId, ReadingId readingId, CancellationToken cancellationToken);

    /// <summary>Same shape as <see cref="GetByUserAndDateAsync"/> but untracked, for queries that never write.</summary>
    Task<MeasurementDay?> FindReadOnlyAsync(UserId userId, DateOnly localDate, CancellationToken cancellationToken);

    void Add(MeasurementDay day);
}
