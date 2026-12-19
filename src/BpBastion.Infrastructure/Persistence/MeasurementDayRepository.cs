using BpBastion.Application.Measurements;
using BpBastion.Domain.Common;
using BpBastion.Domain.Measurements;
using BpBastion.Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;

namespace BpBastion.Infrastructure.Persistence;

internal sealed class MeasurementDayRepository(BpDbContext db) : IMeasurementDayRepository
{
    public Task<MeasurementDay?> GetByUserAndDateAsync(
        UserId userId,
        DateOnly localDate,
        CancellationToken cancellationToken) =>
        WithSessions(db.MeasurementDays)
            .FirstOrDefaultAsync(d => d.UserId == userId && d.LocalDate == localDate, cancellationToken);

    public Task<MeasurementDay?> GetByUserAndReadingIdAsync(
        UserId userId,
        ReadingId readingId,
        CancellationToken cancellationToken) =>
        WithSessions(db.MeasurementDays)
            .FirstOrDefaultAsync(
                d => d.UserId == userId && d.Sessions.Any(s => s.Readings.Any(r => r.Id == readingId)),
                cancellationToken);

    public Task<MeasurementDay?> FindReadOnlyAsync(
        UserId userId,
        DateOnly localDate,
        CancellationToken cancellationToken) =>
        WithSessions(db.MeasurementDays.AsNoTracking())
            .FirstOrDefaultAsync(d => d.UserId == userId && d.LocalDate == localDate, cancellationToken);

    public void Add(MeasurementDay day)
    {
        ArgumentNullException.ThrowIfNull(day);
        db.MeasurementDays.Add(day);
    }

    // ADR 0006: the aggregate holds at most 2 sessions x 3 readings, so one joined query beats split queries.
    private static IQueryable<MeasurementDay> WithSessions(IQueryable<MeasurementDay> query) =>
        query
            .Include(d => d.Sessions)
            .ThenInclude(s => s.Readings.OrderBy(r => EF.Property<int>(r, ReadingConfiguration.Ordinal)))
            .AsSingleQuery();
}
