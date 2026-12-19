using BpBastion.Domain.Common;

namespace BpBastion.Application.Statistics;

public sealed record StatsRangeQuery(UserId UserId, DateOnly From, DateOnly To);

// Each handler validates the range (ordered, bounded by StatsLimits) before any database work.

public sealed class GetHistoryHandler(IHistoryQuery history, StatsLimits limits)
{
    public async Task<Result<HistoryView>> HandleAsync(StatsRangeQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var error = StatsErrors.Validate(query.From, query.To, limits);
        if (error is not null)
        {
            return error;
        }

        return await history.GetAsync(query.UserId, query.From, query.To, cancellationToken);
    }
}

public sealed class GetStatsSummaryHandler(IStatsQuery stats, StatsLimits limits)
{
    public async Task<Result<StatsSummaryView>> HandleAsync(StatsRangeQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var error = StatsErrors.Validate(query.From, query.To, limits);
        if (error is not null)
        {
            return error;
        }

        return await stats.GetSummaryAsync(query.UserId, query.From, query.To, cancellationToken);
    }
}

public sealed class GetVariabilityHandler(IStatsQuery stats, StatsLimits limits)
{
    public async Task<Result<VariabilityView>> HandleAsync(StatsRangeQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var error = StatsErrors.Validate(query.From, query.To, limits);
        if (error is not null)
        {
            return error;
        }

        return await stats.GetVariabilityAsync(query.UserId, query.From, query.To, cancellationToken);
    }
}
