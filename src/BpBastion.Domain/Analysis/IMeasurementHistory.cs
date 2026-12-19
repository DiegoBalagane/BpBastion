using BpBastion.Domain.Common;
using BpBastion.Domain.Settings;

namespace BpBastion.Domain.Analysis;

/// <summary>What analysis needs to know about one user in a date range.</summary>
/// <param name="Sessions">Sessions in chronological order (date, then slot).</param>
/// <param name="Thresholds">The user's thresholds, or the defaults when none are saved.</param>
/// <param name="HasEarlierData">The user has data before the start of the range.</param>
public sealed record HistoryWindow(
    IReadOnlyList<SessionSnapshot> Sessions,
    ThresholdProfile Thresholds,
    bool HasEarlierData);

/// <summary>
/// Read port of the analysis service. One bounded database round trip per call (never per session), always
/// scoped to <paramref name="userId"/>. Implemented by Infrastructure.
/// </summary>
public interface IMeasurementHistory
{
    Task<HistoryWindow> LoadAsync(UserId userId, DateOnly rangeStart, DateOnly rangeEnd, CancellationToken cancellationToken);
}
