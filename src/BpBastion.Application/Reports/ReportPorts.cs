using BpBastion.Domain.Common;

namespace BpBastion.Application.Reports;

/// <summary>A doctor report request accepted at the boundary (spec 3.5, 5.4.B).</summary>
public sealed record ReportRequest(Guid ReportId, UserId UserId, DateOnly From, DateOnly To, DateTimeOffset RequestedAtUtc);

/// <summary>Outcome of <see cref="IReportRequests.SubmitAsync"/>.</summary>
public enum ReportSubmission
{
    /// <summary>Stored and the <c>RequestDoctorReport</c> command written to the outbox in one transaction.</summary>
    Accepted,

    /// <summary>The same user already requested this id with the same range: nothing new is stored or sent.</summary>
    AlreadyAccepted,

    /// <summary>The id is taken by another request (other range or other user).</summary>
    IdConflict,
}

/// <summary>Saga progress as the Api shows it.</summary>
public enum ReportStatus
{
    Requested,
    Collecting,
    Rendering,
    Delivering,
    Completed,
    Failed,
}

/// <summary>Read model of one report for its owner.</summary>
public sealed record ReportStatusView(
    Guid Id,
    ReportStatus Status,
    DateOnly From,
    DateOnly To,
    DateTimeOffset RequestedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    DateTimeOffset? CompletedAtUtc,
    DateTimeOffset? FailedAtUtc,
    string? FailureCode,
    string? FailedStep);

/// <summary>
/// Report requests and their saga state (ADR 0022). Implemented on the saga table: the request row is the saga row
/// in its initial state, so an accepted id is visible to <see cref="FindAsync"/> at once and duplicates are caught
/// by the primary key.
/// </summary>
public interface IReportRequests
{
    Task<ReportSubmission> SubmitAsync(ReportRequest request, CancellationToken cancellationToken);

    /// <summary>The report if it exists and belongs to <paramref name="userId"/>; otherwise null.</summary>
    Task<ReportStatusView?> FindAsync(UserId userId, Guid reportId, CancellationToken cancellationToken);

    /// <summary>The user's most recent reports, newest first, at most <paramref name="limit"/>.</summary>
    Task<IReadOnlyList<ReportStatusView>> ListAsync(UserId userId, int limit, CancellationToken cancellationToken);

    /// <summary>Storage key of the rendered PDF if the report exists, belongs to <paramref name="userId"/> and is completed; otherwise null.</summary>
    Task<string?> FindPdfKeyAsync(UserId userId, Guid reportId, CancellationToken cancellationToken);
}

/// <summary>Configurable bound of the report range.</summary>
public sealed record ReportLimits(int MaxRangeDays);
