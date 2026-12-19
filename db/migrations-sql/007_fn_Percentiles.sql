-- bp.fn_Percentiles: P10/P50/P90 of SESSION values (vw_SessionAverage) in [@From, @To] (spec 3.4, 5.7).
-- PERCENTILE_CONT exists only as a window function and accepts no ROWS/RANGE frame, hence OVER () on the
-- already filtered set and TOP (1) to collapse the identical rows. Always returns exactly one row;
-- percentiles are NULL and SessionCount is 0 when the range has no data.
CREATE OR ALTER FUNCTION bp.fn_Percentiles (@UserId uniqueidentifier, @From date, @To date)
RETURNS TABLE
AS
RETURN
WITH Sessions AS (
    SELECT sa.Systolic, sa.Diastolic
    FROM bp.vw_SessionAverage AS sa
    WHERE sa.UserId = @UserId
      AND sa.LocalDate >= @From
      AND sa.LocalDate <= @To
),
Percentiles AS (
    SELECT TOP (1)
        COUNT(*) OVER ()                                                  AS SessionCount,
        PERCENTILE_CONT(0.1) WITHIN GROUP (ORDER BY Systolic) OVER ()     AS SystolicP10,
        PERCENTILE_CONT(0.5) WITHIN GROUP (ORDER BY Systolic) OVER ()     AS SystolicP50,
        PERCENTILE_CONT(0.9) WITHIN GROUP (ORDER BY Systolic) OVER ()     AS SystolicP90,
        PERCENTILE_CONT(0.1) WITHIN GROUP (ORDER BY Diastolic) OVER ()    AS DiastolicP10,
        PERCENTILE_CONT(0.5) WITHIN GROUP (ORDER BY Diastolic) OVER ()    AS DiastolicP50,
        PERCENTILE_CONT(0.9) WITHIN GROUP (ORDER BY Diastolic) OVER ()    AS DiastolicP90
    FROM Sessions
)
SELECT
    COALESCE(p.SessionCount, 0) AS SessionCount,
    p.SystolicP10,
    p.SystolicP50,
    p.SystolicP90,
    p.DiastolicP10,
    p.DiastolicP50,
    p.DiastolicP90
FROM (VALUES (1)) AS anchor (One)
LEFT JOIN Percentiles AS p ON 1 = 1;
