using System.Data;
using BpBastion.Domain.Analysis;
using BpBastion.Domain.Common;
using BpBastion.Domain.Measurements;
using BpBastion.Domain.Settings;
using Dapper;

namespace BpBastion.Infrastructure.Persistence.Reads;

/// <summary>
/// The analysis window in one round trip (three statements in one batch): readings of the range joined to their
/// session and day, the user's thresholds, and whether older data exists. Parameterised, scoped to the user,
/// uses the unique <c>(UserId, LocalDate)</c> index for the range seek.
/// </summary>
internal sealed class MeasurementHistory(IReadConnectionFactory connections) : IMeasurementHistory
{
    private const int CommandTimeoutSeconds = 15;

    private const string Sql = """
        SET NOCOUNT ON;

        SELECT d.LocalDate, s.Slot, r.Systolic, r.Diastolic, r.MeasuredAtUtc
        FROM bp.MeasurementDay AS d
        JOIN bp.Session AS s ON s.DayId = d.Id
        JOIN bp.Reading AS r ON r.SessionId = s.Id
        WHERE d.UserId = @UserId AND d.LocalDate >= @From AND d.LocalDate <= @To
        ORDER BY d.LocalDate, s.Slot, r.Ordinal;

        SELECT NormalSystolicBelow, NormalDiastolicBelow, ElevatedSystolicFrom, ElevatedDiastolicFrom,
               CriticalSystolicFrom, CriticalDiastolicFrom
        FROM bp.ThresholdProfile
        WHERE UserId = @UserId;

        SELECT CASE WHEN EXISTS (SELECT 1 FROM bp.MeasurementDay WHERE UserId = @UserId AND LocalDate < @From)
                    THEN CAST(1 AS bit) ELSE CAST(0 AS bit) END;
        """;

    public async Task<HistoryWindow> LoadAsync(UserId userId, DateOnly rangeStart, DateOnly rangeEnd, CancellationToken cancellationToken)
    {
        var connection = await connections.OpenAsync(cancellationToken);
        var command = new CommandDefinition(
            Sql,
            ReadParameters.For(userId, rangeStart, rangeEnd),
            commandTimeout: CommandTimeoutSeconds,
            cancellationToken: cancellationToken);

        using var grid = await connection.QueryMultipleAsync(command);
        var rows = await grid.ReadAsync<ReadingRow>();
        var profile = await grid.ReadSingleOrDefaultAsync<ThresholdRow>();
        var hasEarlier = await grid.ReadSingleAsync<bool>();

        return new HistoryWindow(GroupIntoSessions(rows), ToProfile(profile), hasEarlier);
    }

    private static List<SessionSnapshot> GroupIntoSessions(IEnumerable<ReadingRow> rows)
    {
        // Rows arrive ordered by (date, slot, ordinal), so a session is a run of equal keys.
        var sessions = new List<SessionSnapshot>();
        var readings = new List<BloodPressure>();
        DateTime? date = null;
        byte slot = 0;
        var last = DateTimeOffset.MinValue;

        foreach (var row in rows)
        {
            if (date is not null && (row.LocalDate != date || row.Slot != slot))
            {
                sessions.Add(Snapshot(date.Value, slot, readings, last));
                readings = [];
            }

            date = row.LocalDate;
            slot = row.Slot;
            var measured = new DateTimeOffset(DateTime.SpecifyKind(row.MeasuredAtUtc, DateTimeKind.Utc));
            last = readings.Count == 0 || measured > last ? measured : last;
            readings.Add(Trusted(row));
        }

        if (date is not null)
        {
            sessions.Add(Snapshot(date.Value, slot, readings, last));
        }

        return sessions;
    }

    private static SessionSnapshot Snapshot(DateTime date, byte slot, List<BloodPressure> readings, DateTimeOffset last) =>
        new(DateOnly.FromDateTime(date), (Slot)slot, readings, last);

    // Rows were validated on write (BR-1, BR-2, check constraints); a failure here is a corrupted row, not user input.
    private static BloodPressure Trusted(ReadingRow row)
    {
        var created = BloodPressure.Create(row.Systolic, row.Diastolic);
        return created.IsSuccess
            ? created.Value
            : throw new InvalidOperationException("A stored reading violates the blood-pressure invariants.");
    }

    private static ThresholdProfile ToProfile(ThresholdRow? row)
    {
        if (row is null)
        {
            return ThresholdProfile.Default;
        }

        var created = ThresholdProfile.Create(
            row.NormalSystolicBelow,
            row.NormalDiastolicBelow,
            row.ElevatedSystolicFrom,
            row.ElevatedDiastolicFrom,
            row.CriticalSystolicFrom,
            row.CriticalDiastolicFrom);
        return created.IsSuccess
            ? created.Value
            : throw new InvalidOperationException("A stored threshold profile is invalid.");
    }

    private sealed class ReadingRow
    {
        public DateTime LocalDate { get; set; }

        public byte Slot { get; set; }

        public int Systolic { get; set; }

        public int Diastolic { get; set; }

        public DateTime MeasuredAtUtc { get; set; }
    }

    private sealed class ThresholdRow
    {
        public int NormalSystolicBelow { get; set; }

        public int NormalDiastolicBelow { get; set; }

        public int ElevatedSystolicFrom { get; set; }

        public int ElevatedDiastolicFrom { get; set; }

        public int CriticalSystolicFrom { get; set; }

        public int CriticalDiastolicFrom { get; set; }
    }
}
