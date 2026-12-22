using BpBastion.Application.Abstractions;
using BpBastion.Domain.Common;
using BpBastion.Domain.Measurements;

namespace BpBastion.Application.Measurements;

/// <summary>BR-14: replaces the values of a reading (typo correction); the old values stay in <c>bp.ReadingRevision</c> (ADR 0017).</summary>
public sealed record CorrectReadingCommand(
    UserId UserId,
    ReadingId ReadingId,
    int Systolic,
    int Diastolic,
    int? Pulse,
    string? Note);

public sealed class CorrectReadingHandler(IMeasurementDayRepository days, IUnitOfWork unitOfWork)
{
    public async Task<Result> HandleAsync(CorrectReadingCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var values = ReadingValuesFactory.Create(command.Systolic, command.Diastolic, command.Pulse, command.Note);
        if (values.IsFailure)
        {
            return values.Error;
        }

        var day = await days.GetByUserAndReadingIdAsync(command.UserId, command.ReadingId, cancellationToken);
        if (day is null)
        {
            return MeasurementErrors.ReadingNotFound;
        }

        var corrected = day.CorrectReading(command.ReadingId, values.Value);
        if (corrected.IsFailure)
        {
            return corrected;
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
