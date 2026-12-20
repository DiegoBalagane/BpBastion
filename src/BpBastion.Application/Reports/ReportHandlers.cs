using BpBastion.Domain.Common;

namespace BpBastion.Application.Reports;

/// <summary>
/// US: request a doctor report (spec 3.5, 5.4.B). The client may supply the id to make retries idempotent;
/// otherwise a Guid v7 is generated. Generation runs asynchronously in the report saga.
/// </summary>
public sealed class RequestReportHandler(IReportRequests reports, ReportLimits limits, TimeProvider clock)
{
    public async Task<Result<Guid>> HandleAsync(
        UserId userId,
        Guid? reportId,
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken)
    {
        if (reportId == Guid.Empty)
        {
            return ReportErrors.InvalidId;
        }

        if (ReportErrors.ValidateRange(from, to, limits) is { } error)
        {
            return error;
        }

        var now = clock.GetUtcNow();
        var id = reportId ?? Guid.CreateVersion7(now);
        var outcome = await reports.SubmitAsync(new ReportRequest(id, userId, from, to, now), cancellationToken);
        return outcome == ReportSubmission.IdConflict ? ReportErrors.IdConflict : Result.Success(id);
    }
}

/// <summary>The caller's recent reports for the Reports view (one query, newest first, bounded).</summary>
public sealed class ListReportsHandler(IReportRequests reports)
{
    public const int Limit = 20;

    public Task<IReadOnlyList<ReportStatusView>> HandleAsync(UserId userId, CancellationToken cancellationToken) =>
        reports.ListAsync(userId, Limit, cancellationToken);
}

/// <summary>Status of one report for its owner; a foreign id answers NotFound like a missing one (ADR 0009).</summary>
public sealed class GetReportStatusHandler(IReportRequests reports)
{
    public async Task<Result<ReportStatusView>> HandleAsync(UserId userId, Guid reportId, CancellationToken cancellationToken)
    {
        var view = await reports.FindAsync(userId, reportId, cancellationToken);
        return view is null ? ReportErrors.NotFound : Result.Success(view);
    }
}
