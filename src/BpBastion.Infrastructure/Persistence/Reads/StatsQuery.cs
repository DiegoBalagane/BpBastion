using BpBastion.Application.Statistics;
using BpBastion.Domain.Analysis;
using BpBastion.Domain.Common;
using Dapper;

namespace BpBastion.Infrastructure.Persistence.Reads;

/// <summary>
/// Statistics in one round trip per endpoint: one batch, several result sets, all reading the indexed view
/// <c>bp.vw_SessionTotals</c> through the S04a objects (ADR 0012, 0013). The 7-day home average is
/// <c>bp.fn_ProtocolWindow</c> anchored at <c>@To - 6</c>. The 30-day home average has no S04a function, so the
/// batch applies the same rules to a 30-day window (ADR 0014). Every value is rounded to display precision
/// by CAST at the end, never before.
/// </summary>
internal sealed class StatsQuery(IReadConnectionFactory connections) : IStatsQuery
{
    private const int CommandTimeoutSeconds = 15;

    // The row shape of HomeAverageRow; shared by the 7-day function call and the 30-day CTE below.
    private const string SummarySql = """
        SET NOCOUNT ON;

        -- 1: descriptive statistics of all readings in the range
        SELECT
            COUNT(DISTINCT t.LocalDate)                                                           AS DaysWithData,
            CAST(COUNT(*) AS int)                                                                 AS SessionCount,
            CAST(ISNULL(SUM(t.ReadingCount), 0) AS int)                                           AS ReadingCount,
            CAST(CAST(SUM(t.SystolicSum) AS decimal(18, 4)) / NULLIF(SUM(t.ReadingCount), 0) AS decimal(9, 2))   AS Systolic,
            CAST(CAST(SUM(t.DiastolicSum) AS decimal(18, 4)) / NULLIF(SUM(t.ReadingCount), 0) AS decimal(9, 2))  AS Diastolic,
            CAST(CAST(SUM(t.PulseSum) AS decimal(18, 4)) / NULLIF(SUM(t.PulseCount), 0) AS decimal(9, 2))        AS Pulse,
            CAST(CAST(SUM(t.SystolicSum - t.DiastolicSum) AS decimal(18, 4)) / NULLIF(SUM(t.ReadingCount), 0) AS decimal(9, 2)) AS PulsePressure
        FROM bp.vw_SessionTotals AS t WITH (NOEXPAND)
        WHERE t.UserId = @UserId AND t.LocalDate >= @From AND t.LocalDate <= @To;

        -- 2: morning - evening (BR-10), averaged over days that have both slots
        SELECT
            CAST(COUNT(ds.MorningEveningSystolicDiff) AS int)                       AS DaysWithBothSlots,
            CAST(AVG(ds.MorningEveningSystolicDiff) AS decimal(9, 2))               AS MorningEveningSystolicDiff,
            CAST(AVG(ds.MorningEveningDiastolicDiff) AS decimal(9, 2))              AS MorningEveningDiastolicDiff
        FROM bp.vw_DailyStats AS ds
        WHERE ds.UserId = @UserId AND ds.LocalDate >= @From AND ds.LocalDate <= @To;

        -- 3: BR-5 class of every daily mean (user thresholds, domain defaults when none)
        SELECT
            CAST(ISNULL(SUM(CASE WHEN c.Class = 1 THEN 1 ELSE 0 END), 0) AS int) AS Normal,
            CAST(ISNULL(SUM(CASE WHEN c.Class = 2 THEN 1 ELSE 0 END), 0) AS int) AS Borderline,
            CAST(ISNULL(SUM(CASE WHEN c.Class = 3 THEN 1 ELSE 0 END), 0) AS int) AS Elevated
        FROM (
            SELECT CASE
                       WHEN ds.Systolic >= COALESCE(tp.ElevatedSystolicFrom, 135)
                         OR ds.Diastolic >= COALESCE(tp.ElevatedDiastolicFrom, 85) THEN 3
                       WHEN ds.Systolic < COALESCE(tp.NormalSystolicBelow, 130)
                        AND ds.Diastolic < COALESCE(tp.NormalDiastolicBelow, 80) THEN 1
                       ELSE 2
                   END AS Class
            FROM bp.vw_DailyStats AS ds
            LEFT JOIN bp.ThresholdProfile AS tp ON tp.UserId = ds.UserId
            WHERE ds.UserId = @UserId AND ds.LocalDate >= @From AND ds.LocalDate <= @To
        ) AS c;

        -- 4: 7-day home average ending at @To (S04a function)
        SELECT w.WindowStart, w.WindowEnd, w.ExcludedDate, w.DaysWithData, w.ReadingCount, w.IncludedReadingCount,
               CAST(w.Completeness AS decimal(9, 4))  AS Completeness,
               w.IsPreliminary,
               CAST(w.Systolic AS decimal(9, 2))      AS Systolic,
               CAST(w.Diastolic AS decimal(9, 2))     AS Diastolic,
               CAST(w.Pulse AS decimal(9, 2))         AS Pulse,
               CAST(w.PulsePressure AS decimal(9, 2)) AS PulsePressure,
               w.Classification
        FROM bp.fn_ProtocolWindow(@UserId, DATEADD(day, -6, @To)) AS w;

        -- 5: 30-day home average ending at @To: the rules of fn_ProtocolWindow on a 30-day window
        --    (first day WITH DATA excluded, completeness = min(readings, 2) per session / (4 x 30), preliminary < 12)
        WITH WindowSessions AS (
            SELECT t.LocalDate, t.ReadingCount, t.SystolicSum, t.DiastolicSum, t.PulseSum, t.PulseCount,
                   DENSE_RANK() OVER (ORDER BY t.LocalDate) AS DayRank
            FROM bp.vw_SessionTotals AS t WITH (NOEXPAND)
            WHERE t.UserId = @UserId AND t.LocalDate >= DATEADD(day, -29, @To) AND t.LocalDate <= @To
        ),
        Summary AS (
            SELECT
                MIN(CASE WHEN DayRank = 1 THEN LocalDate END)                                          AS ExcludedDate,
                COUNT(DISTINCT LocalDate)                                                              AS DaysWithData,
                CAST(ISNULL(SUM(ReadingCount), 0) AS int)                                              AS ReadingCount,
                CAST(ISNULL(SUM(CASE WHEN DayRank > 1 THEN ReadingCount END), 0) AS int)               AS IncludedReadingCount,
                CAST(ISNULL(SUM(CASE WHEN ReadingCount > 2 THEN 2 ELSE ReadingCount END), 0) AS int)   AS ProtocolReadingCount,
                SUM(CASE WHEN DayRank > 1 THEN SystolicSum END)                                        AS SystolicSum,
                SUM(CASE WHEN DayRank > 1 THEN DiastolicSum END)                                       AS DiastolicSum,
                SUM(CASE WHEN DayRank > 1 THEN PulseSum END)                                           AS PulseSum,
                SUM(CASE WHEN DayRank > 1 THEN PulseCount END)                                         AS PulseCount
            FROM WindowSessions
        ),
        Averages AS (
            SELECT sm.*,
                   CAST(sm.SystolicSum AS decimal(18, 4)) / NULLIF(sm.IncludedReadingCount, 0)                       AS Systolic,
                   CAST(sm.DiastolicSum AS decimal(18, 4)) / NULLIF(sm.IncludedReadingCount, 0)                      AS Diastolic,
                   CAST(sm.PulseSum AS decimal(18, 4)) / NULLIF(sm.PulseCount, 0)                                    AS Pulse,
                   CAST(sm.SystolicSum - sm.DiastolicSum AS decimal(18, 4)) / NULLIF(sm.IncludedReadingCount, 0)     AS PulsePressure
            FROM Summary AS sm
        )
        SELECT
            DATEADD(day, -29, @To)                                                  AS WindowStart,
            @To                                                                     AS WindowEnd,
            a.ExcludedDate,
            a.DaysWithData,
            a.ReadingCount,
            a.IncludedReadingCount,
            CAST(CAST(a.ProtocolReadingCount AS decimal(9, 4)) / 120 AS decimal(9, 4)) AS Completeness,
            CAST(CASE WHEN a.IncludedReadingCount < 12 THEN 1 ELSE 0 END AS bit)   AS IsPreliminary,
            CAST(a.Systolic AS decimal(9, 2))                                       AS Systolic,
            CAST(a.Diastolic AS decimal(9, 2))                                      AS Diastolic,
            CAST(a.Pulse AS decimal(9, 2))                                          AS Pulse,
            CAST(a.PulsePressure AS decimal(9, 2))                                  AS PulsePressure,
            CAST(CASE
                WHEN a.Systolic IS NULL THEN NULL
                WHEN a.Systolic >= COALESCE(tp.ElevatedSystolicFrom, 135)
                  OR a.Diastolic >= COALESCE(tp.ElevatedDiastolicFrom, 85) THEN 'Elevated'
                WHEN a.Systolic < COALESCE(tp.NormalSystolicBelow, 130)
                 AND a.Diastolic < COALESCE(tp.NormalDiastolicBelow, 80) THEN 'Normal'
                ELSE 'Borderline'
            END AS varchar(16))                                                     AS Classification
        FROM Averages AS a
        LEFT JOIN bp.ThresholdProfile AS tp ON tp.UserId = @UserId;

        -- 6: percentiles of session values (S04a function)
        SELECT p.SessionCount,
               CAST(p.SystolicP10 AS decimal(9, 2))  AS SystolicP10,
               CAST(p.SystolicP50 AS decimal(9, 2))  AS SystolicP50,
               CAST(p.SystolicP90 AS decimal(9, 2))  AS SystolicP90,
               CAST(p.DiastolicP10 AS decimal(9, 2)) AS DiastolicP10,
               CAST(p.DiastolicP50 AS decimal(9, 2)) AS DiastolicP50,
               CAST(p.DiastolicP90 AS decimal(9, 2)) AS DiastolicP90
        FROM bp.fn_Percentiles(@UserId, @From, @To) AS p;
        """;

    private const string VariabilitySql = """
        SET NOCOUNT ON;

        SELECT v.DayCount, v.MinimumDays, v.Status,
               CAST(v.SystolicSd AS decimal(9, 2))  AS SystolicSd,
               CAST(v.SystolicCv AS decimal(9, 2))  AS SystolicCv,
               CAST(v.SystolicArv AS decimal(9, 2)) AS SystolicArv,
               CAST(v.DiastolicSd AS decimal(9, 2))  AS DiastolicSd,
               CAST(v.DiastolicCv AS decimal(9, 2))  AS DiastolicCv,
               CAST(v.DiastolicArv AS decimal(9, 2)) AS DiastolicArv
        FROM bp.fn_VariabilityIndices(@UserId, @From, @To) AS v;
        """;

    public async Task<StatsSummaryView> GetSummaryAsync(
        UserId userId,
        DateOnly rangeStart,
        DateOnly rangeEnd,
        CancellationToken cancellationToken)
    {
        var connection = await connections.OpenAsync(cancellationToken);
        var command = new CommandDefinition(
            SummarySql,
            ReadParameters.For(userId, rangeStart, rangeEnd),
            commandTimeout: CommandTimeoutSeconds,
            cancellationToken: cancellationToken);

        using var grid = await connection.QueryMultipleAsync(command);
        var range = await grid.ReadSingleAsync<RangeRow>();
        var slots = await grid.ReadSingleAsync<SlotDiffRow>();
        var classes = await grid.ReadSingleAsync<ClassRow>();
        var week = await grid.ReadSingleAsync<HomeAverageRow>();
        var month = await grid.ReadSingleAsync<HomeAverageRow>();
        var percentiles = await grid.ReadSingleAsync<PercentilesRow>();

        return new StatsSummaryView(
            rangeStart,
            rangeEnd,
            new RangeStatsView(
                range.DaysWithData,
                range.SessionCount,
                range.ReadingCount,
                range.Systolic,
                range.Diastolic,
                range.Pulse,
                range.PulsePressure,
                slots.DaysWithBothSlots,
                slots.MorningEveningSystolicDiff,
                slots.MorningEveningDiastolicDiff),
            week.ToView(),
            month.ToView(),
            new ClassDistributionView(classes.Normal, classes.Borderline, classes.Elevated),
            percentiles.ToView());
    }

    public async Task<VariabilityView> GetVariabilityAsync(
        UserId userId,
        DateOnly rangeStart,
        DateOnly rangeEnd,
        CancellationToken cancellationToken)
    {
        var connection = await connections.OpenAsync(cancellationToken);
        var command = new CommandDefinition(
            VariabilitySql,
            ReadParameters.For(userId, rangeStart, rangeEnd),
            commandTimeout: CommandTimeoutSeconds,
            cancellationToken: cancellationToken);

        using var grid = await connection.QueryMultipleAsync(command);
        var row = await grid.ReadSingleAsync<VariabilityRow>();

        var ok = string.Equals(row.Status, "Ok", StringComparison.Ordinal);
        return new VariabilityView(
            rangeStart,
            rangeEnd,
            ok ? VariabilityStatus.Ok : VariabilityStatus.InsufficientData,
            row.DayCount,
            row.MinimumDays,
            Math.Max(0, row.MinimumDays - row.DayCount),
            ok ? new VariabilityIndices(row.SystolicSd!.Value, row.SystolicCv!.Value, row.SystolicArv!.Value) : null,
            ok ? new VariabilityIndices(row.DiastolicSd!.Value, row.DiastolicCv!.Value, row.DiastolicArv!.Value) : null);
    }

    // Dapper materialises these by column name.
    private sealed class RangeRow
    {
        public int DaysWithData { get; set; }

        public int SessionCount { get; set; }

        public int ReadingCount { get; set; }

        public decimal? Systolic { get; set; }

        public decimal? Diastolic { get; set; }

        public decimal? Pulse { get; set; }

        public decimal? PulsePressure { get; set; }
    }

    private sealed class SlotDiffRow
    {
        public int DaysWithBothSlots { get; set; }

        public decimal? MorningEveningSystolicDiff { get; set; }

        public decimal? MorningEveningDiastolicDiff { get; set; }
    }

    private sealed class ClassRow
    {
        public int Normal { get; set; }

        public int Borderline { get; set; }

        public int Elevated { get; set; }
    }

    private sealed class HomeAverageRow
    {
        public DateTime WindowStart { get; set; }

        public DateTime WindowEnd { get; set; }

        public DateTime? ExcludedDate { get; set; }

        public int DaysWithData { get; set; }

        public int ReadingCount { get; set; }

        public int IncludedReadingCount { get; set; }

        public decimal Completeness { get; set; }

        public bool IsPreliminary { get; set; }

        public decimal? Systolic { get; set; }

        public decimal? Diastolic { get; set; }

        public decimal? Pulse { get; set; }

        public decimal? PulsePressure { get; set; }

        public string? Classification { get; set; }

        public HomeAverageView ToView() => new(
            DateOnly.FromDateTime(WindowStart),
            DateOnly.FromDateTime(WindowEnd),
            ExcludedDate is { } excluded ? DateOnly.FromDateTime(excluded) : null,
            DaysWithData,
            ReadingCount,
            IncludedReadingCount,
            Completeness,
            IsPreliminary,
            Systolic,
            Diastolic,
            Pulse,
            PulsePressure,
            Classification is null ? null : Enum.Parse<ReadingClassification>(Classification));
    }

    private sealed class PercentilesRow
    {
        public int SessionCount { get; set; }

        public decimal? SystolicP10 { get; set; }

        public decimal? SystolicP50 { get; set; }

        public decimal? SystolicP90 { get; set; }

        public decimal? DiastolicP10 { get; set; }

        public decimal? DiastolicP50 { get; set; }

        public decimal? DiastolicP90 { get; set; }

        public PercentilesView ToView() => new(
            SessionCount,
            SessionCount == 0 ? null : new PercentileTriple(SystolicP10!.Value, SystolicP50!.Value, SystolicP90!.Value),
            SessionCount == 0 ? null : new PercentileTriple(DiastolicP10!.Value, DiastolicP50!.Value, DiastolicP90!.Value));
    }

    private sealed class VariabilityRow
    {
        public int DayCount { get; set; }

        public int MinimumDays { get; set; }

        public string Status { get; set; } = string.Empty;

        public decimal? SystolicSd { get; set; }

        public decimal? SystolicCv { get; set; }

        public decimal? SystolicArv { get; set; }

        public decimal? DiastolicSd { get; set; }

        public decimal? DiastolicCv { get; set; }

        public decimal? DiastolicArv { get; set; }
    }
}
