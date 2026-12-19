using BpBastion.Application.Abstractions;
using BpBastion.Domain.Measurements;

namespace BpBastion.Application.Analysis;

/// <summary>
/// In-process reaction to committed reading changes (spec 5.4.A step 3, BR-14): a recorded, corrected or removed
/// reading re-runs the synchronous detectors. Idempotent, so a retried event creates no duplicate alert.
/// </summary>
public sealed class AnalysisEventListener(RunAnalysisHandler handler, AnalysisGate gate)
    : IDomainEventListener<ReadingRecorded>,
      IDomainEventListener<ReadingCorrected>,
      IDomainEventListener<ReadingRemoved>
{
    public Task OnAsync(ReadingRecorded domainEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        return RunAsync(domainEvent.UserId, domainEvent.LocalDate, cancellationToken);
    }

    public Task OnAsync(ReadingCorrected domainEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        return RunAsync(domainEvent.UserId, domainEvent.LocalDate, cancellationToken);
    }

    public Task OnAsync(ReadingRemoved domainEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        return RunAsync(domainEvent.UserId, domainEvent.LocalDate, cancellationToken);
    }

    private async Task RunAsync(Domain.Common.UserId userId, DateOnly date, CancellationToken cancellationToken)
    {
        if (gate.IsSuspended)
        {
            return;
        }

        await handler.HandleChangeAsync(userId, date, cancellationToken);
    }
}
