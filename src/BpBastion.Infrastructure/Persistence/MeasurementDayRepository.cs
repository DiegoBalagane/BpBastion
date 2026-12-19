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
        db.MeasurementDays
            .Include(d => d.Sessions)
            .ThenInclude(s => s.Readings.OrderBy(r => EF.Property<int>(r, ReadingConfiguration.Ordinal)))
            .AsSingleQuery() // ADR 0006: the aggregate holds at most 2 sessions x 3 readings.
            .FirstOrDefaultAsync(d => d.UserId == userId && d.LocalDate == localDate, cancellationToken);

    public void Add(MeasurementDay day)
    {
        ArgumentNullException.ThrowIfNull(day);
        db.MeasurementDays.Add(day);
    }
}
