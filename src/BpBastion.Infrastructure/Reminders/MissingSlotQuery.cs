using BpBastion.Application.Abstractions;
using BpBastion.Application.Privacy;
using BpBastion.Application.Reminders;
using BpBastion.Application.Settings;
using BpBastion.Domain.Common;
using BpBastion.Domain.Measurements;
using BpBastion.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BpBastion.Infrastructure.Reminders;

/// <summary>
/// Calls <c>bp.usp_GetMissingSlots</c> (spec 5.7): one parameterized round trip for all users, no per-user queries.
/// The defaults for users without saved settings come from <see cref="EffectiveUserSettings"/>, so the procedure holds
/// no copy of them (ADR 0024).
/// </summary>
internal sealed class MissingSlotQuery(BpDbContext db, IBpMetrics metrics, TimeProvider clock) : IMissingSlotQuery
{
    public async Task<IReadOnlyList<MissingSlot>> FindAsync(
        DateTimeOffset asOfUtc,
        EffectiveUserSettings defaults,
        ReminderOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(defaults);
        ArgumentNullException.ThrowIfNull(options);

        var asOf = asOfUtc.UtcDateTime;
        var zone = defaults.TimeZoneId;
        var morning = defaults.MorningSlotTime.ToTimeSpan();
        var evening = defaults.EveningSlotTime.ToTimeSpan();
        var grace = (int)defaults.Grace.TotalMinutes;
        var maxOverdue = (int)options.MaxOverdue.TotalMinutes;
        var maxRows = options.BatchSize;
        var consentVersion = HealthDataConsentPolicy.CurrentVersion;

        var start = clock.GetTimestamp();
        var succeeded = false;
        List<Row> rows;
        try
        {
            rows = await db.Database
                .SqlQuery<Row>($"""
                    EXEC bp.usp_GetMissingSlots
                        @AsOfUtc = {asOf},
                        @DefaultTimeZoneId = {zone},
                        @DefaultMorningSlotTime = {morning},
                        @DefaultEveningSlotTime = {evening},
                        @DefaultGraceMinutes = {grace},
                        @MaxOverdueMinutes = {maxOverdue},
                        @MaxRows = {maxRows},
                        @ConsentVersion = {consentVersion}
                    """)
                .ToListAsync(cancellationToken);
            succeeded = true;
        }
        finally
        {
            metrics.SqlQueryExecuted("missing_slots", clock.GetElapsedTime(start), succeeded);
        }

        return rows
            .Select(r => new MissingSlot(
                new UserId(r.UserId),
                r.LocalDate,
                (Slot)r.Slot,
                new DateTimeOffset(DateTime.SpecifyKind(r.DeadlineUtc, DateTimeKind.Utc))))
            .ToList();
    }

    // Names match the procedure's result columns (EF SqlQuery maps by column name).
    internal sealed record Row(Guid UserId, DateOnly LocalDate, byte Slot, DateTime DeadlineUtc);
}
