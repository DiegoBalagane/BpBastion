-- bp.fn_VariabilityIndices: day-to-day variability of daily means in [@From, @To] (BR-8; ADR 0011).
-- SD = sample standard deviation (STDEV), CV = SD / mean * 100, ARV = mean |x(i) - x(i-1)| over CONSECUTIVE
-- DAYS WITH DATA (LAG skips missing calendar days). BR-8 gate: with fewer than 6 days of data the row has
-- Status = 'InsufficientData' and NULL indices instead of numbers. Always returns exactly one row.
CREATE OR ALTER FUNCTION bp.fn_VariabilityIndices (@UserId uniqueidentifier, @From date, @To date)
RETURNS TABLE
AS
RETURN
WITH Steps AS (
    SELECT
        ds.Systolic,
        ds.Diastolic,
        ABS(ds.Systolic - LAG(ds.Systolic) OVER (ORDER BY ds.LocalDate))   AS SystolicStep,
        ABS(ds.Diastolic - LAG(ds.Diastolic) OVER (ORDER BY ds.LocalDate)) AS DiastolicStep
    FROM bp.vw_DailyStats AS ds
    WHERE ds.UserId = @UserId
      AND ds.LocalDate >= @From
      AND ds.LocalDate <= @To
),
Aggregates AS (
    SELECT
        COUNT(*)            AS DayCount,
        AVG(Systolic)       AS MeanSystolic,
        AVG(Diastolic)      AS MeanDiastolic,
        STDEV(Systolic)     AS SystolicSd,
        STDEV(Diastolic)    AS DiastolicSd,
        AVG(SystolicStep)   AS SystolicArv,
        AVG(DiastolicStep)  AS DiastolicArv
    FROM Steps
)
SELECT
    a.DayCount,
    6                                                                         AS MinimumDays,
    CAST(CASE WHEN a.DayCount >= 6 THEN 'Ok' ELSE 'InsufficientData' END AS varchar(16)) AS Status,
    CASE WHEN a.DayCount >= 6 THEN a.SystolicSd END                           AS SystolicSd,
    CASE WHEN a.DayCount >= 6 THEN a.SystolicSd / CAST(a.MeanSystolic AS float) * 100 END   AS SystolicCv,
    CASE WHEN a.DayCount >= 6 THEN a.SystolicArv END                          AS SystolicArv,
    CASE WHEN a.DayCount >= 6 THEN a.DiastolicSd END                          AS DiastolicSd,
    CASE WHEN a.DayCount >= 6 THEN a.DiastolicSd / CAST(a.MeanDiastolic AS float) * 100 END AS DiastolicCv,
    CASE WHEN a.DayCount >= 6 THEN a.DiastolicArv END                         AS DiastolicArv
FROM Aggregates AS a;
