using BpBastion.Domain.Common;

namespace BpBastion.Domain.Measurements;

/// <summary>
/// Aggregate root: one user's local calendar day with at most one session per slot (BR-3).
/// Optimistic concurrency (RowVersion) is a persistence concern mapped in Infrastructure.
/// </summary>
public sealed class MeasurementDay : AggregateRoot<MeasurementDayId>
{
    /// <summary>BR-4: allowed clock skew between the user's device and the server.</summary>
    public static readonly TimeSpan ClockSkewTolerance = TimeSpan.FromMinutes(5);

    private readonly List<MeasurementSession> _sessions = [];

    private MeasurementDay(MeasurementDayId id, UserId userId, DateOnly localDate)
        : base(id)
    {
        UserId = userId;
        LocalDate = localDate;
    }

    public UserId UserId { get; }

    /// <summary>The calendar day in the user's time zone (NFR-I18N).</summary>
    public DateOnly LocalDate { get; }

    public IReadOnlyList<MeasurementSession> Sessions => _sessions;

    /// <summary>BR-11 per day: exact mean of all readings of the day; <c>null</c> for a day without readings.</summary>
    public BloodPressureAverage? Average
    {
        get
        {
            var readings = _sessions.SelectMany(s => s.Readings).Select(r => r.Values).ToList();
            return readings.Count == 0 ? null : BloodPressureAverage.Of(readings);
        }
    }

    public static MeasurementDay Create(UserId userId, DateOnly localDate, TimeProvider clock)
    {
        if (userId.IsEmpty)
        {
            throw new ArgumentException("User id must not be empty.", nameof(userId));
        }

        return new MeasurementDay(MeasurementDayId.New(clock), userId, localDate);
    }

    /// <summary>
    /// Records a reading in <paramref name="slot"/> (BR-3, BR-4). <paramref name="userTimeZone"/> is the user's
    /// zone already resolved from its IANA id by the caller (ADR 0003).
    /// </summary>
    public Result<ReadingId> RecordReading(
        Slot slot,
        ReadingValues values,
        DateTimeOffset measuredAt,
        TimeZoneInfo userTimeZone,
        TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(userTimeZone);
        ArgumentNullException.ThrowIfNull(clock);

        if (!Enum.IsDefined(slot))
        {
            return MeasurementErrors.InvalidSlot;
        }

        var measuredAtUtc = measuredAt.ToUniversalTime();
        var nowUtc = clock.GetUtcNow();
        if (measuredAtUtc > nowUtc + ClockSkewTolerance)
        {
            return MeasurementErrors.ReadingInFuture;
        }

        if (ToLocalDate(measuredAtUtc, userTimeZone) != LocalDate)
        {
            return MeasurementErrors.ReadingOutsideDay;
        }

        var session = FindSession(slot);
        if (session is { IsFull: true })
        {
            return MeasurementErrors.SessionFull;
        }

        var isBackfilled = LocalDate < ToLocalDate(nowUtc, userTimeZone);
        var reading = Reading.Create(ReadingId.New(clock), values, measuredAtUtc, isBackfilled);
        if (session is null)
        {
            session = MeasurementSession.Start(slot, reading);
            _sessions.Add(session);
        }
        else
        {
            session.Add(reading);
        }

        Raise(new ReadingRecorded(
            UserId, Id, LocalDate, reading.Id, slot, session.Average, measuredAtUtc, isBackfilled));
        return reading.Id;
    }

    /// <summary>BR-14: corrects a typo; the old values are kept as a revision (ADR 0017).</summary>
    public Result CorrectReading(ReadingId readingId, ReadingValues values)
    {
        ArgumentNullException.ThrowIfNull(values);

        if (!TryFindReading(readingId, out var session, out var reading))
        {
            return MeasurementErrors.ReadingNotFound;
        }

        reading.Correct(values);
        Raise(new ReadingCorrected(UserId, Id, LocalDate, readingId, session.Slot, session.Average));
        return Result.Success();
    }

    /// <summary>BR-14: removes a reading; a session left empty is dropped.</summary>
    public Result RemoveReading(ReadingId readingId)
    {
        if (!TryFindReading(readingId, out var session, out var reading))
        {
            return MeasurementErrors.ReadingNotFound;
        }

        session.Remove(reading);
        BloodPressureAverage? sessionAverage = null;
        if (session.IsEmpty)
        {
            _sessions.Remove(session);
        }
        else
        {
            sessionAverage = session.Average;
        }

        Raise(new ReadingRemoved(UserId, Id, LocalDate, readingId, session.Slot, sessionAverage));
        return Result.Success();
    }

    private static DateOnly ToLocalDate(DateTimeOffset instantUtc, TimeZoneInfo timeZone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instantUtc, timeZone).DateTime);

    private MeasurementSession? FindSession(Slot slot) => _sessions.Find(s => s.Slot == slot);

    private bool TryFindReading(
        ReadingId readingId,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out MeasurementSession? session,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Reading? reading)
    {
        foreach (var candidate in _sessions)
        {
            reading = candidate.Find(readingId);
            if (reading is not null)
            {
                session = candidate;
                return true;
            }
        }

        session = null;
        reading = null;
        return false;
    }
}
