using BpBastion.Application.Reports;
using BpBastion.Contracts.Reports;
using BpBastion.Domain.Common;
using BpBastion.Infrastructure.Persistence;
using MassTransit;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace BpBastion.Infrastructure.Reports;

/// <summary>
/// Api side of the report saga (ADR 0022). A request inserts the saga row in state <c>Initial</c> and writes
/// <see cref="RequestDoctorReport"/> to the bus outbox in the same SaveChanges, so either both exist or neither.
/// The primary key on the report id makes a repeated request idempotent without a race window.
/// </summary>
internal sealed class ReportRequests(BpDbContext db, IPublishEndpoint publisher) : IReportRequests
{
    // SQL Server: 2627 = primary key constraint violation.
    private const int PrimaryKeyViolation = 2627;

    public async Task<ReportSubmission> SubmitAsync(ReportRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (await FindOwnerAsync(request.ReportId, cancellationToken) is { } existing)
        {
            return Compare(existing, request);
        }

        db.ReportSagas.Add(new ReportSagaState
        {
            CorrelationId = request.ReportId,
            CurrentState = ReportStates.Initial,
            UserId = request.UserId.Value,
            RangeFrom = request.From,
            RangeTo = request.To,
            RequestedAtUtc = request.RequestedAtUtc,
            UpdatedAtUtc = request.RequestedAtUtc,
        });

        // Message id = report id: the saga endpoint's inbox drops any second copy (NFR-REL).
        await publisher.Publish(
            new RequestDoctorReport(request.ReportId, request.UserId.Value, request.From, request.To, request.RequestedAtUtc),
            context => context.MessageId = request.ReportId,
            cancellationToken);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return ReportSubmission.Accepted;
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: PrimaryKeyViolation })
        {
            // A concurrent request with the same id won: drop our row and its outbox message, answer like a repeat.
            db.ChangeTracker.Clear();
            var winner = await FindOwnerAsync(request.ReportId, cancellationToken)
                ?? throw new InvalidOperationException("The conflicting report row disappeared.", ex);
            return Compare(winner, request);
        }
    }

    public async Task<ReportStatusView?> FindAsync(UserId userId, Guid reportId, CancellationToken cancellationToken)
    {
        var row = await db.ReportSagas.AsNoTracking()
            .Where(s => s.CorrelationId == reportId && s.UserId == userId.Value)
            .Select(s => new
            {
                s.CorrelationId,
                s.CurrentState,
                s.RangeFrom,
                s.RangeTo,
                s.RequestedAtUtc,
                s.UpdatedAtUtc,
                s.CompletedAtUtc,
                s.FailedAtUtc,
                s.FailureCode,
                s.FailedStep,
            })
            .FirstOrDefaultAsync(cancellationToken);

        return row is null
            ? null
            : new ReportStatusView(
                row.CorrelationId,
                ToStatus(row.CurrentState),
                row.RangeFrom,
                row.RangeTo,
                row.RequestedAtUtc,
                row.UpdatedAtUtc,
                row.CompletedAtUtc,
                row.FailedAtUtc,
                row.FailureCode,
                row.FailedStep);
    }

    public async Task<IReadOnlyList<ReportStatusView>> ListAsync(UserId userId, int limit, CancellationToken cancellationToken)
    {
        var rows = await db.ReportSagas.AsNoTracking()
            .Where(s => s.UserId == userId.Value)
            .OrderByDescending(s => s.RequestedAtUtc)
            .Take(limit)
            .Select(s => new
            {
                s.CorrelationId,
                s.CurrentState,
                s.RangeFrom,
                s.RangeTo,
                s.RequestedAtUtc,
                s.UpdatedAtUtc,
                s.CompletedAtUtc,
                s.FailedAtUtc,
                s.FailureCode,
                s.FailedStep,
            })
            .ToListAsync(cancellationToken);

        return rows
            .Select(r => new ReportStatusView(
                r.CorrelationId,
                ToStatus(r.CurrentState),
                r.RangeFrom,
                r.RangeTo,
                r.RequestedAtUtc,
                r.UpdatedAtUtc,
                r.CompletedAtUtc,
                r.FailedAtUtc,
                r.FailureCode,
                r.FailedStep))
            .ToList();
    }

    public async Task<string?> FindPdfKeyAsync(UserId userId, Guid reportId, CancellationToken cancellationToken) =>
        await db.ReportSagas.AsNoTracking()
            .Where(s => s.CorrelationId == reportId && s.UserId == userId.Value && s.CurrentState == ReportStates.Completed)
            .Select(s => s.PdfKey)
            .FirstOrDefaultAsync(cancellationToken);

    private Task<Owner?> FindOwnerAsync(Guid reportId, CancellationToken cancellationToken) =>
        db.ReportSagas.AsNoTracking()
            .Where(s => s.CorrelationId == reportId)
            .Select(s => new Owner(s.UserId, s.RangeFrom, s.RangeTo))
            .FirstOrDefaultAsync(cancellationToken);

    private static ReportSubmission Compare(Owner existing, ReportRequest request) =>
        existing.UserId == request.UserId.Value && existing.From == request.From && existing.To == request.To
            ? ReportSubmission.AlreadyAccepted
            : ReportSubmission.IdConflict;

    internal static ReportStatus ToStatus(string state) => state switch
    {
        ReportStates.Initial => ReportStatus.Requested,
        ReportStates.Collecting => ReportStatus.Collecting,
        ReportStates.Rendering => ReportStatus.Rendering,
        ReportStates.Delivering => ReportStatus.Delivering,
        ReportStates.Completed => ReportStatus.Completed,
        ReportStates.Failed => ReportStatus.Failed,
        _ => throw new InvalidOperationException($"Unknown report saga state '{state}'."),
    };

    private sealed record Owner(Guid UserId, DateOnly From, DateOnly To);
}
