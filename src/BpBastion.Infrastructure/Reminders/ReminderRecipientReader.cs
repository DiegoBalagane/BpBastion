using BpBastion.Application.Privacy;
using BpBastion.Application.Reminders;
using BpBastion.Domain.Common;
using BpBastion.Domain.Measurements;
using BpBastion.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BpBastion.Infrastructure.Reminders;

/// <summary>
/// The recipient, the opt-out flag and "does the slot have a session now" in one parameterized query, filtered by the
/// user id (the e-mail lives on <c>auth.User</c>, the flag on <c>bp.UserSettings</c>, which may not exist yet).
/// </summary>
internal sealed class ReminderRecipientReader(BpDbContext db) : IReminderRecipientReader
{
    public async Task<ReminderRecipient?> GetAsync(UserId userId, DateOnly localDate, Slot slot, CancellationToken cancellationToken)
    {
        var owner = userId.Value;
        var date = localDate;
        var slotValue = (byte)slot;
        var version = HealthDataConsentPolicy.CurrentVersion;
        var rows = await db.Database
            .SqlQuery<Row>($"""
                SELECT u.[Email], u.[DisplayName],
                       CAST(CASE WHEN COALESCE(s.[ReminderOptOut], 0) = 1 OR NOT EXISTS (
                                SELECT 1 FROM [auth].[HealthDataConsent] AS c
                                WHERE c.[UserId] = {owner} AND c.[WithdrawnAtUtc] IS NULL AND c.[Version] = {version})
                            THEN 1 ELSE 0 END AS bit) AS [OptedOut],
                       CAST(CASE WHEN EXISTS (
                                SELECT 1 FROM [bp].[MeasurementDay] AS d
                                INNER JOIN [bp].[Session] AS ss ON ss.[DayId] = d.[Id]
                                WHERE d.[UserId] = {owner} AND d.[LocalDate] = {date} AND ss.[Slot] = {slotValue})
                            THEN 1 ELSE 0 END AS bit) AS [SlotHasSession]
                FROM [auth].[User] AS u
                LEFT JOIN [bp].[UserSettings] AS s ON s.[UserId] = u.[Id]
                WHERE u.[Id] = {owner}
                """)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var row = rows.SingleOrDefault();
        return row is null || string.IsNullOrWhiteSpace(row.Email)
            ? null
            : new ReminderRecipient(row.Email, row.DisplayName ?? string.Empty, row.OptedOut, row.SlotHasSession);
    }

    internal sealed record Row(string? Email, string? DisplayName, bool OptedOut, bool SlotHasSession);
}
