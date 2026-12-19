using BpBastion.Application.Settings;
using BpBastion.Domain.Common;
using BpBastion.Domain.Measurements;

namespace BpBastion.Application.Measurements;

/// <summary>US-2: slots of one local day with their status.</summary>
public sealed record GetDayQuery(UserId UserId, DateOnly Date);

/// <summary>BR-12: <see cref="Missing"/> = not measured yet and still on time; <see cref="Overdue"/> = past slot time + grace.</summary>
public enum SlotStatus
{
    Missing = 1,
    Done = 2,
    Overdue = 3,
}

public sealed record DayView(
    DateOnly Date,
    string TimeZone,
    IReadOnlyList<SlotView> Slots);

public sealed record SlotView(
    Slot Slot,
    SlotStatus Status,
    TimeOnly SlotTime,
    TimeOnly OverdueAfter,
    SessionAverageView? Average,
    IReadOnlyList<ReadingView> Readings);

public sealed record SessionAverageView(decimal Systolic, decimal Diastolic, decimal? Pulse, decimal PulsePressure);

public sealed record ReadingView(
    ReadingId Id,
    int Systolic,
    int Diastolic,
    int? Pulse,
    string? Note,
    DateTimeOffset MeasuredAtUtc,
    bool IsBackfilled);

public sealed class GetDayHandler(
    IMeasurementDayRepository days,
    IUserSettingsReader settingsReader,
    TimeProvider clock)
{
    private static readonly Slot[] Slots = [Slot.Morning, Slot.Evening];

    public async Task<Result<DayView>> HandleAsync(GetDayQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (!MeasurementRequestErrors.IsSupported(query.Date))
        {
            return MeasurementRequestErrors.DateOutOfRange;
        }

        var settings = await settingsReader.GetAsync(query.UserId, cancellationToken);
        var nowLocal = TimeZoneInfo.ConvertTime(clock.GetUtcNow(), settings.ResolveTimeZone()).DateTime;
        var day = await days.FindReadOnlyAsync(query.UserId, query.Date, cancellationToken);

        var slots = Slots.Select(slot =>
        {
            var session = day?.Sessions.FirstOrDefault(s => s.Slot == slot);
            var slotTime = settings.SlotTime(slot);
            var overdueAt = query.Date.ToDateTime(slotTime, DateTimeKind.Unspecified) + settings.Grace;

            var status = session is not null ? SlotStatus.Done
                : nowLocal > overdueAt ? SlotStatus.Overdue
                : SlotStatus.Missing;

            return new SlotView(
                slot,
                status,
                slotTime,
                TimeOnly.FromDateTime(overdueAt),
                session is null ? null : ToView(session.Average),
                session is null ? [] : session.Readings.Select(ToView).ToList());
        }).ToList();

        return new DayView(query.Date, settings.TimeZoneId, slots);
    }

    private static SessionAverageView ToView(BloodPressureAverage average) =>
        new(average.Systolic, average.Diastolic, average.Pulse, average.PulsePressure);

    private static ReadingView ToView(Reading reading) => new(
        reading.Id,
        reading.BloodPressure.Systolic,
        reading.BloodPressure.Diastolic,
        reading.Pulse?.BeatsPerMinute,
        reading.Note?.Text,
        reading.MeasuredAtUtc,
        reading.IsBackfilled);
}
