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

    void Add(MeasurementDay day);
}
