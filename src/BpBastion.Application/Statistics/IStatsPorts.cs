using BpBastion.Domain.Common;

namespace BpBastion.Application.Statistics;

/// <summary>Read port for chart data. One database round trip per call; always scoped to <paramref name="userId"/>.</summary>
public interface IHistoryQuery
{
    Task<HistoryView> GetAsync(UserId userId, DateOnly rangeStart, DateOnly rangeEnd, CancellationToken cancellationToken);
}

/// <summary>Read port for statistics. One database round trip per call; always scoped to <c>userId</c>.</summary>
public interface IStatsQuery
{
    Task<StatsSummaryView> GetSummaryAsync(UserId userId, DateOnly rangeStart, DateOnly rangeEnd, CancellationToken cancellationToken);

    Task<VariabilityView> GetVariabilityAsync(UserId userId, DateOnly rangeStart, DateOnly rangeEnd, CancellationToken cancellationToken);
}
