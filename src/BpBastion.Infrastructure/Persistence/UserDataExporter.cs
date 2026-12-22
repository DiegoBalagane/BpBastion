using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using BpBastion.Application.Privacy;
using BpBastion.Domain.Analysis;
using BpBastion.Domain.Common;
using BpBastion.Domain.Measurements;
using BpBastion.Infrastructure.Persistence.Reads;
using Dapper;
using Microsoft.EntityFrameworkCore;

namespace BpBastion.Infrastructure.Persistence;

/// <summary>
/// GDPR access/portability export (US-8): profile, settings, every reading, the revisions of corrected or removed
/// readings (<c>bp.ReadingRevision</c>), and alerts. Each collection is read unbuffered and written as it arrives, so
/// memory stays flat however much history exists. Every query is filtered by the user id.
/// </summary>
internal sealed class UserDataExporter(BpDbContext db, IReadConnectionFactory connections, TimeProvider clock) : IUserDataExporter
{
    private const int CommandTimeoutSeconds = 60;
    private const int FlushEvery = 500;

    private const string ReadingsSql = """
        SELECT d.LocalDate, s.Slot, r.Id AS ReadingId, r.Ordinal, r.MeasuredAtUtc,
               r.Systolic, r.Diastolic, r.Pulse, r.Note, r.IsBackfilled
        FROM bp.MeasurementDay AS d
        JOIN bp.Session AS s ON s.DayId = d.Id
        JOIN bp.Reading AS r ON r.SessionId = s.Id
        WHERE d.UserId = @UserId
        ORDER BY d.LocalDate, s.Slot, r.Ordinal;
        """;

    private const string RevisionsSql = """
        SELECT h.ReadingId, h.SessionId, h.Ordinal, h.MeasuredAtUtc, h.Systolic, h.Diastolic, h.Pulse, h.Note,
               h.IsBackfilled, h.Operation, h.RevisedAtUtc
        FROM bp.ReadingRevision AS h
        WHERE h.UserId = @UserId
        ORDER BY h.RevisedAtUtc, h.Id;
        """;

    private const string AlertsSql = """
        SELECT a.Id, a.DetectorId, a.Type, a.Severity, a.Status, a.WindowFrom, a.WindowTo,
               a.OccurredAtUtc, a.CreatedAtUtc, a.AcknowledgedAtUtc, a.Explanation, a.Evidence
        FROM bp.Alert AS a
        WHERE a.UserId = @UserId
        ORDER BY a.OccurredAtUtc, a.Id;
        """;

    private const string RemindersSql = """
        SELECT r.LocalDate, r.Slot, r.DueAtUtc, r.CreatedAtUtc
        FROM bp.ReminderSent AS r
        WHERE r.UserId = @UserId
        ORDER BY r.LocalDate, r.Slot;
        """;

    private const string ReportsSql = """
        SELECT r.CorrelationId AS ReportId, r.CurrentState, r.RangeFrom, r.RangeTo, r.RequestedAtUtc,
               r.CompletedAtUtc, r.FailedAtUtc, r.FailureCode, r.FailedStep
        FROM bp.ReportSagaState AS r
        WHERE r.UserId = @UserId
        ORDER BY r.RequestedAtUtc, r.CorrelationId;
        """;

    public async Task WriteAsync(UserId userId, Utf8JsonWriter writer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(writer);

        writer.WriteStartObject();
        writer.WriteString("exportedAtUtc", clock.GetUtcNow().UtcDateTime);
        writer.WriteNumber("formatVersion", 1);

        await WriteProfileAsync(userId, writer, cancellationToken);
        await WriteSettingsAsync(userId, writer, cancellationToken);
        await WriteAccountSecurityAsync(userId, writer, cancellationToken);
        await WriteConsentsAsync(userId, writer, cancellationToken);

        var connection = await connections.OpenAsync(cancellationToken);
        await WriteReadingsAsync(connection, userId, writer, cancellationToken);
        await WriteRevisionsAsync(connection, userId, writer, cancellationToken);
        await WriteAlertsAsync(connection, userId, writer, cancellationToken);
        await WriteReportsAsync(connection, userId, writer, cancellationToken);
        await WriteRemindersAsync(connection, userId, writer, cancellationToken);

        writer.WriteEndObject();
        await writer.FlushAsync(cancellationToken);
    }

    private async Task WriteProfileAsync(UserId userId, Utf8JsonWriter writer, CancellationToken cancellationToken)
    {
        var profile = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId.Value)
            .Select(u => new { u.DisplayName, u.Email, u.CreatedAtUtc })
            .FirstOrDefaultAsync(cancellationToken);

        writer.WriteStartObject("profile");
        writer.WriteString("userId", userId.Value);
        writer.WriteString("displayName", profile?.DisplayName);
        writer.WriteString("email", profile?.Email);
        if (profile is not null)
        {
            writer.WriteString("createdAtUtc", profile.CreatedAtUtc.UtcDateTime);
        }

        writer.WriteEndObject();
    }

    private async Task WriteSettingsAsync(UserId userId, Utf8JsonWriter writer, CancellationToken cancellationToken)
    {
        var settings = await db.UserSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == userId, cancellationToken);
        if (settings is null)
        {
            writer.WriteNull("settings");
            return;
        }

        var t = settings.Thresholds;
        writer.WriteStartObject("settings");
        writer.WriteString("timeZoneId", settings.TimeZoneId);
        writer.WriteString("morningSlotTime", settings.MorningSlotTime.ToString("HH:mm", CultureInfo.InvariantCulture));
        writer.WriteString("eveningSlotTime", settings.EveningSlotTime.ToString("HH:mm", CultureInfo.InvariantCulture));
        writer.WriteNumber("graceMinutes", settings.GraceMinutes);
        writer.WriteBoolean("reminderOptOut", settings.ReminderOptOut);
        writer.WriteStartObject("thresholds");
        writer.WriteNumber("normalSystolicBelow", t.NormalSystolicBelow);
        writer.WriteNumber("normalDiastolicBelow", t.NormalDiastolicBelow);
        writer.WriteNumber("elevatedSystolicFrom", t.ElevatedSystolicFrom);
        writer.WriteNumber("elevatedDiastolicFrom", t.ElevatedDiastolicFrom);
        writer.WriteNumber("criticalSystolicFrom", t.CriticalSystolicFrom);
        writer.WriteNumber("criticalDiastolicFrom", t.CriticalDiastolicFrom);
        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    /// <summary>Account security (ADR 0040): states and timestamps, never a secret or a hash.</summary>
    private async Task WriteAccountSecurityAsync(UserId userId, Utf8JsonWriter writer, CancellationToken cancellationToken)
    {
        var account = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId.Value)
            .Select(u => new { u.EmailConfirmed, u.TwoFactorEnabled })
            .FirstOrDefaultAsync(cancellationToken);

        writer.WriteStartObject("accountSecurity");
        writer.WriteBoolean("emailConfirmed", account?.EmailConfirmed ?? false);
        writer.WriteBoolean("twoStepVerification", account?.TwoFactorEnabled ?? false);

        writer.WriteStartArray("accountTokens");
        var tokens = db.AccountTokens.AsNoTracking()
            .Where(t => t.UserId == userId.Value)
            .OrderBy(t => t.CreatedAtUtc)
            .Select(t => new { t.Purpose, t.NewEmail, t.CreatedAtUtc, t.ExpiresAtUtc, t.UsedAtUtc })
            .AsAsyncEnumerable();
        await foreach (var t in tokens.WithCancellation(cancellationToken))
        {
            writer.WriteStartObject();
            writer.WriteString("purpose", t.Purpose.ToString());
            writer.WriteString("newEmail", t.NewEmail);
            writer.WriteString("createdAtUtc", t.CreatedAtUtc.UtcDateTime);
            if (t.Purpose != Identity.AccountTokenPurpose.RecoveryCode)
            {
                writer.WriteString("expiresAtUtc", t.ExpiresAtUtc.UtcDateTime);
            }

            WriteNullableInstant(writer, "usedAtUtc", t.UsedAtUtc?.UtcDateTime);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();

        writer.WriteStartArray("adminActions");
        var actions = db.AdminAudit.AsNoTracking()
            .Where(a => a.UserId == userId.Value)
            .OrderBy(a => a.AtUtc)
            .Select(a => new { a.Action, a.AtUtc })
            .AsAsyncEnumerable();
        await foreach (var a in actions.WithCancellation(cancellationToken))
        {
            writer.WriteStartObject();
            writer.WriteString("action", a.Action);
            writer.WriteString("atUtc", a.AtUtc.UtcDateTime);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    /// <summary>Consents to processing health data (ADR 0043), withdrawn ones included.</summary>
    private async Task WriteConsentsAsync(UserId userId, Utf8JsonWriter writer, CancellationToken cancellationToken)
    {
        writer.WriteStartArray("consents");
        var consents = db.HealthDataConsents.AsNoTracking()
            .Where(c => c.UserId == userId.Value)
            .OrderBy(c => c.GrantedAtUtc)
            .Select(c => new { c.Version, c.GrantedAtUtc, c.WithdrawnAtUtc })
            .AsAsyncEnumerable();
        await foreach (var c in consents.WithCancellation(cancellationToken))
        {
            writer.WriteStartObject();
            writer.WriteString("purpose", "healthData");
            writer.WriteString("version", c.Version);
            writer.WriteString("grantedAtUtc", c.GrantedAtUtc.UtcDateTime);
            WriteNullableInstant(writer, "withdrawnAtUtc", c.WithdrawnAtUtc?.UtcDateTime);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static async Task WriteReadingsAsync(DbConnection connection, UserId userId, Utf8JsonWriter writer, CancellationToken ct)
    {
        writer.WriteStartArray("readings");
        var written = 0;
        await foreach (var r in connection.QueryUnbufferedAsync<ReadingRow>(ReadingsSql, new { UserId = userId.Value }, commandTimeout: CommandTimeoutSeconds).WithCancellation(ct))
        {
            writer.WriteStartObject();
            writer.WriteString("readingId", r.ReadingId);
            writer.WriteString("localDate", DateOnly.FromDateTime(r.LocalDate).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            writer.WriteString("slot", ((Slot)r.Slot).ToString());
            writer.WriteNumber("ordinal", r.Ordinal);
            writer.WriteString("measuredAtUtc", Utc(r.MeasuredAtUtc));
            writer.WriteNumber("systolic", r.Systolic);
            writer.WriteNumber("diastolic", r.Diastolic);
            WriteNullableNumber(writer, "pulse", r.Pulse);
            writer.WriteString("note", r.Note);
            writer.WriteBoolean("isBackfilled", r.IsBackfilled);
            writer.WriteEndObject();
            await FlushPeriodicallyAsync(writer, ++written, ct);
        }

        writer.WriteEndArray();
    }

    private static async Task WriteRevisionsAsync(DbConnection connection, UserId userId, Utf8JsonWriter writer, CancellationToken ct)
    {
        writer.WriteStartArray("readingRevisions");
        var written = 0;
        await foreach (var r in connection.QueryUnbufferedAsync<RevisionRow>(RevisionsSql, new { UserId = userId.Value }, commandTimeout: CommandTimeoutSeconds).WithCancellation(ct))
        {
            writer.WriteStartObject();
            writer.WriteString("readingId", r.ReadingId);
            writer.WriteString("sessionId", r.SessionId);
            writer.WriteNumber("ordinal", r.Ordinal);
            writer.WriteString("measuredAtUtc", Utc(r.MeasuredAtUtc));
            writer.WriteNumber("systolic", r.Systolic);
            writer.WriteNumber("diastolic", r.Diastolic);
            WriteNullableNumber(writer, "pulse", r.Pulse);
            writer.WriteString("note", r.Note);
            writer.WriteBoolean("isBackfilled", r.IsBackfilled);
            writer.WriteString("operation", r.Operation == "D" ? "removed" : "corrected");
            writer.WriteString("revisedAtUtc", Utc(r.RevisedAtUtc));
            writer.WriteEndObject();
            await FlushPeriodicallyAsync(writer, ++written, ct);
        }

        writer.WriteEndArray();
    }

    private static async Task WriteAlertsAsync(DbConnection connection, UserId userId, Utf8JsonWriter writer, CancellationToken ct)
    {
        writer.WriteStartArray("alerts");
        var written = 0;
        await foreach (var a in connection.QueryUnbufferedAsync<AlertRow>(AlertsSql, new { UserId = userId.Value }, commandTimeout: CommandTimeoutSeconds).WithCancellation(ct))
        {
            writer.WriteStartObject();
            writer.WriteString("alertId", a.Id);
            writer.WriteString("detectorId", a.DetectorId);
            writer.WriteString("type", ((AnomalyType)a.Type).ToString());
            writer.WriteString("severity", ((AnomalySeverity)a.Severity).ToString());
            writer.WriteString("status", ((AlertStatus)a.Status).ToString());
            writer.WriteString("windowFrom", DateOnly.FromDateTime(a.WindowFrom).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            writer.WriteString("windowTo", DateOnly.FromDateTime(a.WindowTo).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            writer.WriteString("occurredAtUtc", Utc(a.OccurredAtUtc));
            writer.WriteString("createdAtUtc", Utc(a.CreatedAtUtc));
            if (a.AcknowledgedAtUtc is { } acknowledged)
            {
                writer.WriteString("acknowledgedAtUtc", Utc(acknowledged));
            }
            else
            {
                writer.WriteNull("acknowledgedAtUtc");
            }

            writer.WriteString("explanation", a.Explanation);
            writer.WritePropertyName("evidence");
            writer.WriteRawValue(a.Evidence); // stored as a JSON object (CK_Alert_EvidenceJson)
            writer.WriteEndObject();
            await FlushPeriodicallyAsync(writer, ++written, ct);
        }

        writer.WriteEndArray();
    }

    /// <summary>Doctor report requests and their outcome (ADR 0022). The PDF files are derived data and not part of the export.</summary>
    private static async Task WriteReportsAsync(DbConnection connection, UserId userId, Utf8JsonWriter writer, CancellationToken ct)
    {
        writer.WriteStartArray("reports");
        var written = 0;
        await foreach (var r in connection.QueryUnbufferedAsync<ReportRow>(ReportsSql, new { UserId = userId.Value }, commandTimeout: CommandTimeoutSeconds).WithCancellation(ct))
        {
            writer.WriteStartObject();
            writer.WriteString("reportId", r.ReportId);
            writer.WriteString("status", Reports.ReportRequests.ToStatus(r.CurrentState).ToString());
            writer.WriteString("from", DateOnly.FromDateTime(r.RangeFrom).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            writer.WriteString("to", DateOnly.FromDateTime(r.RangeTo).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            writer.WriteString("requestedAtUtc", Utc(r.RequestedAtUtc));
            WriteNullableInstant(writer, "completedAtUtc", r.CompletedAtUtc);
            WriteNullableInstant(writer, "failedAtUtc", r.FailedAtUtc);
            writer.WriteString("failureCode", r.FailureCode);
            writer.WriteString("failedStep", r.FailedStep);
            writer.WriteEndObject();
            await FlushPeriodicallyAsync(writer, ++written, ct);
        }

        writer.WriteEndArray();
    }

    /// <summary>Slots the user was reminded about (ADR 0024).</summary>
    private static async Task WriteRemindersAsync(DbConnection connection, UserId userId, Utf8JsonWriter writer, CancellationToken ct)
    {
        writer.WriteStartArray("reminders");
        var written = 0;
        await foreach (var r in connection.QueryUnbufferedAsync<ReminderRow>(RemindersSql, new { UserId = userId.Value }, commandTimeout: CommandTimeoutSeconds).WithCancellation(ct))
        {
            writer.WriteStartObject();
            writer.WriteString("localDate", DateOnly.FromDateTime(r.LocalDate).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            writer.WriteString("slot", ((Slot)r.Slot).ToString());
            writer.WriteString("dueAtUtc", Utc(r.DueAtUtc));
            writer.WriteString("remindedAtUtc", Utc(r.CreatedAtUtc));
            writer.WriteEndObject();
            await FlushPeriodicallyAsync(writer, ++written, ct);
        }

        writer.WriteEndArray();
    }

    private static void WriteNullableInstant(Utf8JsonWriter writer, string name, DateTime? value)
    {
        if (value is { } instant)
        {
            writer.WriteString(name, Utc(instant));
        }
        else
        {
            writer.WriteNull(name);
        }
    }

    private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static void WriteNullableNumber(Utf8JsonWriter writer, string name, int? value)
    {
        if (value is { } number)
        {
            writer.WriteNumber(name, number);
        }
        else
        {
            writer.WriteNull(name);
        }
    }

    private static Task FlushPeriodicallyAsync(Utf8JsonWriter writer, int written, CancellationToken cancellationToken) =>
        written % FlushEvery == 0 ? writer.FlushAsync(cancellationToken) : Task.CompletedTask;

    private sealed record ReadingRow(
        DateTime LocalDate,
        byte Slot,
        Guid ReadingId,
        int Ordinal,
        DateTime MeasuredAtUtc,
        int Systolic,
        int Diastolic,
        int? Pulse,
        string? Note,
        bool IsBackfilled);

    private sealed record RevisionRow(
        Guid ReadingId,
        Guid SessionId,
        int Ordinal,
        DateTime MeasuredAtUtc,
        int Systolic,
        int Diastolic,
        int? Pulse,
        string? Note,
        bool IsBackfilled,
        string Operation,
        DateTime RevisedAtUtc);

    private sealed record ReportRow(
        Guid ReportId,
        string CurrentState,
        DateTime RangeFrom,
        DateTime RangeTo,
        DateTime RequestedAtUtc,
        DateTime? CompletedAtUtc,
        DateTime? FailedAtUtc,
        string? FailureCode,
        string? FailedStep);

    private sealed record ReminderRow(DateTime LocalDate, byte Slot, DateTime DueAtUtc, DateTime CreatedAtUtc);

    private sealed record AlertRow(
        Guid Id,
        string DetectorId,
        byte Type,
        byte Severity,
        byte Status,
        DateTime WindowFrom,
        DateTime WindowTo,
        DateTime OccurredAtUtc,
        DateTime CreatedAtUtc,
        DateTime? AcknowledgedAtUtc,
        string Explanation,
        string Evidence);
}
