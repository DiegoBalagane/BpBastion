using BpBastion.Application.Notifications;
using BpBastion.Application.Privacy;
using BpBastion.Domain.Analysis;
using BpBastion.Domain.Common;
using BpBastion.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BpBastion.Infrastructure.Notifications;

/// <summary>
/// Loads an alert together with its owner's e-mail in a single parameterized query (join on the owner id, filtered by
/// both the alert id and the user id). The e-mail lives on <c>auth.User</c> (S10a), not in the settings table.
/// </summary>
internal sealed class AlertNotificationReader(BpDbContext db) : IAlertNotificationReader
{
    public async Task<AlertNotificationData?> GetAsync(AlertId alertId, UserId userId, CancellationToken cancellationToken)
    {
        var id = alertId.Value;
        var owner = userId.Value;
        var version = HealthDataConsentPolicy.CurrentVersion;
        var rows = await db.Database
            .SqlQuery<Row>($"""
                SELECT a.[DetectorId], a.[Severity], a.[Status], a.[WindowFrom], a.[WindowTo], a.[Explanation], a.[Evidence],
                       u.[Email], u.[DisplayName]
                FROM [bp].[Alert] AS a
                INNER JOIN [auth].[User] AS u ON u.[Id] = a.[UserId]
                WHERE a.[Id] = {id} AND a.[UserId] = {owner}
                  AND EXISTS (SELECT 1 FROM [auth].[HealthDataConsent] AS c
                              WHERE c.[UserId] = {owner} AND c.[WithdrawnAtUtc] IS NULL AND c.[Version] = {version})
                """)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Id is the primary key: at most one row; the list avoids composing TOP(1) without ORDER BY.
        var row = rows.SingleOrDefault();
        if (row is null || string.IsNullOrWhiteSpace(row.Email))
        {
            return null;
        }

        return new AlertNotificationData(
            alertId,
            row.DetectorId,
            (AnomalySeverity)row.Severity,
            (AlertStatus)row.Status,
            row.WindowFrom,
            row.WindowTo,
            row.Explanation,
            EvidenceJson.Read(row.Evidence),
            row.Email,
            row.DisplayName ?? string.Empty);
    }

    // Names match the selected columns (EF SqlQuery maps by column name).
    internal sealed record Row(
        string DetectorId,
        byte Severity,
        byte Status,
        DateOnly WindowFrom,
        DateOnly WindowTo,
        string Explanation,
        string Evidence,
        string? Email,
        string? DisplayName);
}
