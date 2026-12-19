using BpBastion.Domain.Analysis;
using BpBastion.Domain.Common;

namespace BpBastion.Application.Analysis;

/// <summary>Outcome counts only: nothing here is health data.</summary>
public sealed record AnalysisRunSummary(int Findings, int NewAlerts, int SkippedDetectors, int Superseded, int Reopened);

/// <summary>
/// Runs the synchronous detectors for the sessions in a date range and stores their findings idempotently (BR-13).
/// Triggered after every committed reading change (<see cref="AnalysisEventListener"/>) and by bulk writers.
/// </summary>
public sealed class RunAnalysisHandler(
    AnalysisService analysis,
    IAlertRepository alerts,
    AnalysisOptions options,
    TimeProvider clock)
{
    public async Task<AnalysisRunSummary> HandleAsync(
        UserId userId,
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken)
    {
        var result = await analysis.AnalyzeAsync(userId, from, to, cancellationToken);
        var raised = result.Anomalies.Select(a => Alert.Raise(userId, a, clock)).ToList();
        var (superseded, reopened) = await alerts.ReconcileAsync(
            userId, from, to, result.Evaluated, [.. raised.Select(a => a.DedupKey)], cancellationToken);
        var added = await alerts.AddNewAsync(raised, cancellationToken);
        return new AnalysisRunSummary(raised.Count, added, result.Skipped.Count, superseded, reopened);
    }

    /// <summary>
    /// After a change on <paramref name="date"/>: that day and the following <see cref="AnalysisOptions.ContextDays"/>
    /// are re-evaluated, because a changed session shifts the baseline and the streaks of the sessions after it.
    /// </summary>
    public Task<AnalysisRunSummary> HandleChangeAsync(UserId userId, DateOnly date, CancellationToken cancellationToken) =>
        HandleAsync(userId, date, date.AddDays(options.ContextDays), cancellationToken);
}
