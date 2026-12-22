using BpBastion.Application.Abstractions;
using BpBastion.Domain.Common;
using BpBastion.Domain.Measurements;

namespace BpBastion.Application.Measurements;

/// <summary>BR-14: removes a reading; the old values stay in <c>bp.ReadingRevision</c> (ADR 0017).</summary>
public sealed record RemoveReadingCommand(UserId UserId, ReadingId ReadingId);

public sealed class RemoveReadingHandler(IMeasurementDayRepository days, IUnitOfWork unitOfWork)
{
    public async Task<Result> HandleAsync(RemoveReadingCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var day = await days.GetByUserAndReadingIdAsync(command.UserId, command.ReadingId, cancellationToken);
        if (day is null)
        {
            return MeasurementErrors.ReadingNotFound;
        }

        var removed = day.RemoveReading(command.ReadingId);
        if (removed.IsFailure)
        {
            return removed;
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
