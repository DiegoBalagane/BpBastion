using BpBastion.Application.Abstractions;
using BpBastion.Application.Settings;
using BpBastion.Domain.Common;
using BpBastion.Domain.Measurements;

namespace BpBastion.Application.Measurements;

/// <summary>US-1: records a reading in a slot of the current or an earlier local day.</summary>
public sealed record RecordReadingCommand(
    UserId UserId,
    DateOnly Date,
    Slot Slot,
    int Systolic,
    int Diastolic,
    int? Pulse,
    string? Note);

public sealed record RecordedReading(
    ReadingId ReadingId,
    DateOnly Date,
    Slot Slot,
    DateTimeOffset MeasuredAtUtc,
    bool IsBackfilled);

public sealed class RecordReadingHandler(
    IMeasurementDayRepository days,
    IUserSettingsReader settingsReader,
    IUnitOfWork unitOfWork,
    IBpMetrics metrics,
    TimeProvider clock)
{
    public async Task<Result<RecordedReading>> HandleAsync(RecordReadingCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (!MeasurementRequestErrors.IsSupported(command.Date))
        {
            return MeasurementRequestErrors.DateOutOfRange;
        }

        var values = ReadingValuesFactory.Create(command.Systolic, command.Diastolic, command.Pulse, command.Note);
        if (values.IsFailure)
        {
            return Result.Failure<RecordedReading>(values.Error);
        }

        var settings = await settingsReader.GetAsync(command.UserId, cancellationToken);
        var timeZone = settings.ResolveTimeZone();
        var now = clock.GetUtcNow();
        var measuredAt = ResolveMeasuredAt(command, settings, timeZone, now);

        var day = await days.GetByUserAndDateAsync(command.UserId, command.Date, cancellationToken);
        var isNewDay = day is null;
        day ??= MeasurementDay.Create(command.UserId, command.Date, clock);

        var recorded = day.RecordReading(command.Slot, values.Value, measuredAt, timeZone, clock);
        if (recorded.IsFailure)
        {
            return Result.Failure<RecordedReading>(recorded.Error);
        }

        if (isNewDay)
        {
            days.Add(day);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        metrics.ReadingRecorded(command.Slot.ToString().ToLowerInvariant());

        var reading = day.Sessions.SelectMany(s => s.Readings).First(r => r.Id == recorded.Value);
        return new RecordedReading(reading.Id, day.LocalDate, command.Slot, reading.MeasuredAtUtc, reading.IsBackfilled);
    }

    /// <summary>
    /// The API carries no timestamp: today's reading is "now"; another day is stamped at the slot's local time
    /// on that day, so a future date is rejected by BR-4 and a past one is recorded as backfilled.
    /// </summary>
    private static DateTimeOffset ResolveMeasuredAt(
        RecordReadingCommand command,
        EffectiveUserSettings settings,
        TimeZoneInfo timeZone,
        DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, timeZone).DateTime);
        if (command.Date == today || !Enum.IsDefined(command.Slot))
        {
            return now;
        }

        var local = command.Date.ToDateTime(settings.SlotTime(command.Slot), DateTimeKind.Unspecified);
        if (timeZone.IsInvalidTime(local))
        {
            local = local.AddHours(1); // DST gap: the wall-clock time does not exist, use the next hour.
        }

        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, timeZone), TimeSpan.Zero);
    }
}
