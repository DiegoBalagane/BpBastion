using System.Data;
using BpBastion.Application.Statistics;
using BpBastion.Domain.Common;
using BpBastion.Domain.Measurements;
using Dapper;

namespace BpBastion.Infrastructure.Persistence.Reads;

/// <summary>
/// Chart data in one round trip: two SELECTs in one batch, both range seeks on the indexed view (ADR 0013).
/// Rolling values come from <c>bp.vw_Rolling</c>, whose frame needs the user's earlier days, so only the user
/// predicate is pushed below the window functions (ADR 0012).
/// </summary>
internal sealed class HistoryQuery(IReadConnectionFactory connections) : IHistoryQuery
{
    private const int CommandTimeoutSeconds = 15;

    private const string Sql = """
        SET NOCOUNT ON;

        SELECT sa.LocalDate, sa.Slot, sa.ReadingCount,
               CAST(sa.Systolic AS decimal(9, 2))      AS Systolic,
               CAST(sa.Diastolic AS decimal(9, 2))     AS Diastolic,
               CAST(sa.Pulse AS decimal(9, 2))         AS Pulse,
               CAST(sa.PulsePressure AS decimal(9, 2)) AS PulsePressure
        FROM bp.vw_SessionAverage AS sa
        WHERE sa.UserId = @UserId AND sa.LocalDate >= @From AND sa.LocalDate <= @To
        ORDER BY sa.LocalDate, sa.Slot;

        SELECT r.LocalDate,
               CAST(r.Systolic AS decimal(9, 2))        AS Systolic,
               CAST(r.Diastolic AS decimal(9, 2))       AS Diastolic,
               r.RollingDayCount,
               r.RollingSpanDays,
               CAST(r.RollingSystolic AS decimal(9, 2)) AS RollingSystolic,
               CAST(r.RollingDiastolic AS decimal(9, 2)) AS RollingDiastolic
        FROM bp.vw_Rolling AS r
        WHERE r.UserId = @UserId AND r.LocalDate >= @From AND r.LocalDate <= @To
        ORDER BY r.LocalDate;
        """;

    public async Task<HistoryView> GetAsync(UserId userId, DateOnly rangeStart, DateOnly rangeEnd, CancellationToken cancellationToken)
    {
        var connection = await connections.OpenAsync(cancellationToken);
        var command = new CommandDefinition(
            Sql,
            ReadParameters.For(userId, rangeStart, rangeEnd),
            commandTimeout: CommandTimeoutSeconds,
            cancellationToken: cancellationToken);

        using var grid = await connection.QueryMultipleAsync(command);
        var sessions = await grid.ReadAsync<SessionRow>();
        var days = await grid.ReadAsync<DayRow>();

        return new HistoryView(
            rangeStart,
            rangeEnd,
            [.. sessions.Select(s => new SessionPoint(
                DateOnly.FromDateTime(s.LocalDate),
                (Slot)s.Slot,
                s.ReadingCount,
                s.Systolic,
                s.Diastolic,
                s.Pulse,
                s.PulsePressure))],
            [.. days.Select(d => new DayPoint(
                DateOnly.FromDateTime(d.LocalDate),
                d.Systolic,
                d.Diastolic,
                d.RollingDayCount,
                d.RollingSpanDays,
                d.RollingSystolic,
                d.RollingDiastolic))]);
    }

    // Dapper materialises these by column name.
    private sealed class SessionRow
    {
        public DateTime LocalDate { get; set; }

        public byte Slot { get; set; }

        public int ReadingCount { get; set; }

        public decimal Systolic { get; set; }

        public decimal Diastolic { get; set; }

        public decimal? Pulse { get; set; }

        public decimal PulsePressure { get; set; }
    }

    private sealed class DayRow
    {
        public DateTime LocalDate { get; set; }

        public decimal Systolic { get; set; }

        public decimal Diastolic { get; set; }

        public int RollingDayCount { get; set; }

        public int RollingSpanDays { get; set; }

        public decimal RollingSystolic { get; set; }

        public decimal RollingDiastolic { get; set; }
    }
}

internal static class ReadParameters
{
    /// <summary>
    /// Dates travel as <c>date</c> (not datetime): a datetime parameter would convert the indexed column and
    /// lose the range seek.
    /// </summary>
    public static DynamicParameters For(UserId userId, DateOnly from, DateOnly to)
    {
        var parameters = new DynamicParameters();
        parameters.Add("UserId", userId.Value, DbType.Guid);
        parameters.Add("From", from.ToDateTime(TimeOnly.MinValue), DbType.Date);
        parameters.Add("To", to.ToDateTime(TimeOnly.MinValue), DbType.Date);
        return parameters;
    }
}
