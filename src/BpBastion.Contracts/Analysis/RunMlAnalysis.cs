namespace BpBastion.Contracts.Analysis;

/// <summary>
/// Command (spec 5.4.D, queue <c>analysis-batch</c>): run the ML.NET detectors for one user over a date range. Sent by the
/// nightly batch for every eligible user and by <c>POST /api/analysis/run</c>. Ids and dates only, no measurements.
/// Message id = <see cref="RequestId"/> (consumer inbox dedup); the analysis itself is idempotent (BR-13).
/// </summary>
/// <param name="RequestId">Unique id of the request (Guid v7).</param>
/// <param name="UserId">Owner of the data to analyse.</param>
/// <param name="From">First local day whose findings are reconciled.</param>
/// <param name="To">Last local day whose findings are reconciled.</param>
/// <param name="Trigger"><c>nightly</c> or <c>on-demand</c>; for logs only.</param>
public sealed record RunMlAnalysis(Guid RequestId, Guid UserId, DateOnly From, DateOnly To, string Trigger);

public static class AnalysisTriggers
{
    public const string Nightly = "nightly";

    public const string OnDemand = "on-demand";
}
