using BpBastion.Contracts.Analysis;
using BpBastion.Domain.Analysis;
using BpBastion.Domain.Common;

namespace BpBastion.Application.Analysis;

public static class MlAnalysisErrors
{
    public static Error InvalidDays(int maxDays) => Error.Validation(
        "analysis.invalid_days",
        $"The number of days must be between 1 and {maxDays}.");
}

/// <summary><c>POST /api/analysis/run</c> (spec 5.4.D): queues the ML.NET detectors for the caller only.</summary>
public sealed class RequestMlAnalysisHandler(IAnalysisRequests requests, AnalysisOptions options, TimeProvider clock)
{
    public async Task<Result<MlAnalysisAccepted>> HandleAsync(UserId userId, int? days, CancellationToken cancellationToken)
    {
        var maxDays = MlDetectionOptions.MaxEvaluationDays;
        var effective = days ?? options.Ml.EvaluationDays;
        if (effective < 1 || effective > maxDays)
        {
            return MlAnalysisErrors.InvalidDays(maxDays);
        }

        var now = clock.GetUtcNow();
        var range = MlAnalysisRange.Last(now, effective);
        var requestId = Guid.CreateVersion7(now);
        await requests.EnqueueAsync(requestId, userId, range, cancellationToken);
        return Result.Success(new MlAnalysisAccepted(requestId, range.From, range.To));
    }
}

public sealed record MlAnalysisAccepted(Guid RequestId, DateOnly From, DateOnly To);

/// <summary>Nightly batch (spec 5.4.D): one query for the eligible users, then commands in chunks. Returns the number queued.</summary>
public sealed class EnqueueMlAnalysisBatchHandler(
    IMlBatchCandidates candidates,
    IMlAnalysisDispatcher dispatcher,
    AnalysisOptions options,
    TimeProvider clock)
{
    public async Task<int> HandleAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var ml = options.Ml;
        var range = MlAnalysisRange.Last(now, ml.EvaluationDays);
        var users = await candidates.FindAsync(range.From.AddDays(-ml.TrainingWindowDays), range, ml.TrainingWindowDays, cancellationToken);
        return await dispatcher.EnqueueAsync(users, range, AnalysisTriggers.Nightly, now, cancellationToken);
    }
}
