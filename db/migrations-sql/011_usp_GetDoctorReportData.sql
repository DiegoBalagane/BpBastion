-- bp.usp_GetDoctorReportData: everything the doctor report (spec 3.5, 5.4.B) needs, in ONE round trip (ADR 0023).
-- Built on the S04a objects (vw_SessionTotals via vw_DailyStats, fn_VariabilityIndices); semantics follow ADR 0012:
--   * the first day WITH DATA inside [@From, @To] is excluded from the home averages and the preliminary check (BR-6),
--     but stays in the daily table (flagged) and in the class distribution;
--   * IsPreliminary = fewer than 12 readings left after that exclusion;
--   * Completeness = min(readings, 2) per session over the whole range / (4 x days in range), 7 days = 28 (ADR 0012);
--   * variability only when >= 6 days of data (BR-8, decided by fn_VariabilityIndices).
-- Result sets, in order: 1 Summary (one row), 2 Daily (one row per day with data), 3 Classes (one row, BR-5 over
-- daily means), 4 Alerts (not superseded, window overlapping the range), 5 Variability (one row).
-- Every set is filtered by @UserId. Values are NOT rounded here: the renderer formats them.
CREATE OR ALTER PROCEDURE bp.usp_GetDoctorReportData
    @UserId uniqueidentifier,
    @From   date,
    @To     date
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    BEGIN TRY
        IF @UserId IS NULL OR @From IS NULL OR @To IS NULL OR @From > @To
            THROW 50010, 'usp_GetDoctorReportData: user and an ordered date range are required.', 1;

        DECLARE @NormalSystolicBelow   int, @NormalDiastolicBelow   int,
                @ElevatedSystolicFrom  int, @ElevatedDiastolicFrom  int;
        SELECT @NormalSystolicBelow  = COALESCE(tp.NormalSystolicBelow, 130),
               @NormalDiastolicBelow = COALESCE(tp.NormalDiastolicBelow, 80),
               @ElevatedSystolicFrom = COALESCE(tp.ElevatedSystolicFrom, 135),
               @ElevatedDiastolicFrom = COALESCE(tp.ElevatedDiastolicFrom, 85)
        FROM (SELECT 1 AS One) AS d
        LEFT JOIN bp.ThresholdProfile AS tp ON tp.UserId = @UserId;

        DECLARE @Days int = DATEDIFF(day, @From, @To) + 1;

        -- 1: Summary
        WITH Sessions AS (
            SELECT t.LocalDate, t.ReadingCount, t.SystolicSum, t.DiastolicSum, t.PulseSum, t.PulseCount,
                   DENSE_RANK() OVER (ORDER BY t.LocalDate) AS DayRank
            FROM bp.vw_SessionTotals AS t WITH (NOEXPAND)
            WHERE t.UserId = @UserId AND t.LocalDate >= @From AND t.LocalDate <= @To
        ),
        Totals AS (
            SELECT
                MIN(CASE WHEN DayRank = 1 THEN LocalDate END)                                   AS ExcludedDate,
                COUNT(DISTINCT LocalDate)                                                       AS DaysWithData,
                COUNT(*)                                                                        AS SessionCount,
                CAST(ISNULL(SUM(ReadingCount), 0) AS int)                                       AS ReadingCount,
                CAST(ISNULL(SUM(CASE WHEN DayRank > 1 THEN ReadingCount END), 0) AS int)        AS IncludedReadingCount,
                CAST(ISNULL(SUM(CASE WHEN ReadingCount > 2 THEN 2 ELSE ReadingCount END), 0) AS int) AS ProtocolReadingCount,
                SUM(CASE WHEN DayRank > 1 THEN SystolicSum END)                                 AS SystolicSum,
                SUM(CASE WHEN DayRank > 1 THEN DiastolicSum END)                                AS DiastolicSum,
                SUM(CASE WHEN DayRank > 1 THEN PulseSum END)                                    AS PulseSum,
                SUM(CASE WHEN DayRank > 1 THEN PulseCount END)                                  AS PulseCount
            FROM Sessions
        ),
        Averages AS (
            SELECT x.*,
                   CAST(x.SystolicSum AS decimal(18, 4)) / NULLIF(x.IncludedReadingCount, 0)                    AS Systolic,
                   CAST(x.DiastolicSum AS decimal(18, 4)) / NULLIF(x.IncludedReadingCount, 0)                   AS Diastolic,
                   CAST(x.PulseSum AS decimal(18, 4)) / NULLIF(x.PulseCount, 0)                                 AS Pulse,
                   CAST(x.SystolicSum - x.DiastolicSum AS decimal(18, 4)) / NULLIF(x.IncludedReadingCount, 0)   AS PulsePressure
            FROM Totals AS x
        )
        SELECT
            @From                                                                   AS RangeFrom,
            @To                                                                     AS RangeTo,
            @Days                                                                   AS DaysInRange,
            a.DaysWithData,
            a.SessionCount,
            a.ReadingCount,
            a.ExcludedDate,
            a.IncludedReadingCount,
            CAST(CASE WHEN a.IncludedReadingCount < 12 THEN 1 ELSE 0 END AS bit)    AS IsPreliminary,
            CAST(a.ProtocolReadingCount AS decimal(18, 4)) / (4 * @Days)            AS Completeness,
            a.Systolic,
            a.Diastolic,
            a.Pulse,
            a.PulsePressure,
            CAST(CASE
                WHEN a.Systolic IS NULL THEN NULL
                WHEN a.Systolic >= @ElevatedSystolicFrom OR a.Diastolic >= @ElevatedDiastolicFrom THEN 'Elevated'
                WHEN a.Systolic < @NormalSystolicBelow AND a.Diastolic < @NormalDiastolicBelow THEN 'Normal'
                ELSE 'Borderline'
            END AS varchar(16))                                                     AS Classification,
            @NormalSystolicBelow   AS NormalSystolicBelow,
            @NormalDiastolicBelow  AS NormalDiastolicBelow,
            @ElevatedSystolicFrom  AS ElevatedSystolicFrom,
            @ElevatedDiastolicFrom AS ElevatedDiastolicFrom
        FROM Averages AS a;

        -- 2: Daily table (days with data), the excluded first day flagged
        SELECT
            ds.LocalDate,
            ds.ReadingCount,
            ds.SessionCount,
            ds.Systolic,
            ds.Diastolic,
            ds.Pulse,
            ds.PulsePressure,
            ds.MorningSystolic,
            ds.MorningDiastolic,
            ds.EveningSystolic,
            ds.EveningDiastolic,
            CAST(CASE WHEN ROW_NUMBER() OVER (ORDER BY ds.LocalDate) = 1 THEN 1 ELSE 0 END AS bit) AS IsExcluded,
            CAST(CASE
                WHEN ds.Systolic >= @ElevatedSystolicFrom OR ds.Diastolic >= @ElevatedDiastolicFrom THEN 'Elevated'
                WHEN ds.Systolic < @NormalSystolicBelow AND ds.Diastolic < @NormalDiastolicBelow THEN 'Normal'
                ELSE 'Borderline'
            END AS varchar(16))                                                     AS Classification
        FROM bp.vw_DailyStats AS ds
        WHERE ds.UserId = @UserId AND ds.LocalDate >= @From AND ds.LocalDate <= @To
        ORDER BY ds.LocalDate;

        -- 3: BR-5 class distribution over daily means
        SELECT
            CAST(ISNULL(SUM(CASE WHEN c.Class = 1 THEN 1 ELSE 0 END), 0) AS int) AS Normal,
            CAST(ISNULL(SUM(CASE WHEN c.Class = 2 THEN 1 ELSE 0 END), 0) AS int) AS Borderline,
            CAST(ISNULL(SUM(CASE WHEN c.Class = 3 THEN 1 ELSE 0 END), 0) AS int) AS Elevated
        FROM (
            SELECT CASE
                       WHEN ds.Systolic >= @ElevatedSystolicFrom OR ds.Diastolic >= @ElevatedDiastolicFrom THEN 3
                       WHEN ds.Systolic < @NormalSystolicBelow AND ds.Diastolic < @NormalDiastolicBelow THEN 1
                       ELSE 2
                   END AS Class
            FROM bp.vw_DailyStats AS ds
            WHERE ds.UserId = @UserId AND ds.LocalDate >= @From AND ds.LocalDate <= @To
        ) AS c;

        -- 4: Alerts (Superseded ones were withdrawn and are not reported)
        SELECT a.OccurredAtUtc, a.DetectorId, a.Severity, a.Status, a.WindowFrom, a.WindowTo, a.Explanation
        FROM bp.Alert AS a
        WHERE a.UserId = @UserId AND a.Status <> 3 AND a.WindowTo >= @From AND a.WindowFrom <= @To
        ORDER BY a.OccurredAtUtc, a.Id;

        -- 5: Variability (BR-8 gate inside the function)
        SELECT v.DayCount, v.MinimumDays, v.Status,
               v.SystolicSd, v.SystolicCv, v.SystolicArv, v.DiastolicSd, v.DiastolicCv, v.DiastolicArv
        FROM bp.fn_VariabilityIndices(@UserId, @From, @To) AS v;
    END TRY
    BEGIN CATCH
        THROW;
    END CATCH;
END;
