using BpBastion.Domain.Common;

namespace BpBastion.Application.Analysis;

/// <summary>The local-date range an ML analysis reconciles: <c>days</c> days ending tomorrow (UTC), so every time zone's "today" is inside.</summary>
public readonly record struct MlAnalysisRange(DateOnly From, DateOnly To)
{
    public static MlAnalysisRange Last(DateTimeOffset nowUtc, int days)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(days, 1);
        var to = DateOnly.FromDateTime(nowUtc.UtcDateTime).AddDays(1);
        return new MlAnalysisRange(to.AddDays(1 - days), to);
    }
}

/// <summary>Api side: queues one on-demand analysis through the bus outbox (the message is committed with the request).</summary>
public interface IAnalysisRequests
{
    Task EnqueueAsync(Guid requestId, UserId userId, MlAnalysisRange range, CancellationToken cancellationToken);
}

/// <summary>Worker side: the users the nightly batch has to analyse, found with one query (never per user).</summary>
public interface IMlBatchCandidates
{
    /// <summary>
    /// Users with at least <paramref name="minimumDays"/> days with data in the last <paramref name="lookbackDays"/> days and
    /// at least one of them inside <paramref name="range"/> (so new or changed data may have created a finding).
    /// </summary>
    Task<IReadOnlyList<UserId>> FindAsync(DateOnly lookbackFrom, MlAnalysisRange range, int minimumDays, CancellationToken cancellationToken);
}

/// <summary>Worker side: queues the commands for a batch of users, committed in chunks through the bus outbox.</summary>
public interface IMlAnalysisDispatcher
{
    Task<int> EnqueueAsync(IReadOnlyList<UserId> users, MlAnalysisRange range, string trigger, DateTimeOffset nowUtc, CancellationToken cancellationToken);
}
