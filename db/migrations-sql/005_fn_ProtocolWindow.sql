-- bp.fn_ProtocolWindow: 7-day home-measurement protocol window (BR-5, BR-6; ADR 0011).
-- Window = calendar days [@From, @From + 6]. The FIRST DAY WITH DATA inside the window is excluded from the
-- averages (DENSE_RANK = 1), so a skipped first calendar day does not let the first measured day in.
-- Completeness counts at most 2 readings per session over all 7 days (the excluded day included) / 28.
-- IsPreliminary = fewer than 12 readings after the exclusion. Classification is BR-5 on the exact average
-- with the user's ThresholdProfile, or the domain defaults (130/80, 135/85) when the user has none.
-- Always returns exactly one row; averages and Classification are NULL when nothing is left after exclusion.
CREATE OR ALTER FUNCTION bp.fn_ProtocolWindow (@UserId uniqueidentifier, @From date)
RETURNS TABLE
AS
RETURN
WITH WindowSessions AS (
    SELECT
        t.LocalDate,
        t.ReadingCount,
        t.SystolicSum,
        t.DiastolicSum,
        t.PulseSum,
        t.PulseCount,
        DENSE_RANK() OVER (ORDER BY t.LocalDate) AS DayRank
    FROM bp.vw_SessionTotals AS t WITH (NOEXPAND)
    WHERE t.UserId = @UserId
      AND t.LocalDate >= @From
      AND t.LocalDate < DATEADD(day, 7, @From)
),
Summary AS (
    SELECT
        MIN(CASE WHEN DayRank = 1 THEN LocalDate END)                                   AS ExcludedDate,
        COUNT(DISTINCT LocalDate)                                                       AS DaysWithData,
        CAST(ISNULL(SUM(ReadingCount), 0) AS int)                                       AS ReadingCount,
        CAST(ISNULL(SUM(CASE WHEN DayRank > 1 THEN ReadingCount END), 0) AS int)        AS IncludedReadingCount,
        CAST(ISNULL(SUM(CASE WHEN ReadingCount > 2 THEN 2 ELSE ReadingCount END), 0) AS int) AS ProtocolReadingCount,
        SUM(CASE WHEN DayRank > 1 THEN SystolicSum END)                                 AS SystolicSum,
        SUM(CASE WHEN DayRank > 1 THEN DiastolicSum END)                                AS DiastolicSum,
        SUM(CASE WHEN DayRank > 1 THEN PulseSum END)                                    AS PulseSum,
        SUM(CASE WHEN DayRank > 1 THEN PulseCount END)                                  AS PulseCount
    FROM WindowSessions
),
Averages AS (
    SELECT
        sm.*,
        CAST(sm.SystolicSum AS decimal(9, 4)) / NULLIF(sm.IncludedReadingCount, 0)                     AS Systolic,
        CAST(sm.DiastolicSum AS decimal(9, 4)) / NULLIF(sm.IncludedReadingCount, 0)                    AS Diastolic,
        CAST(sm.PulseSum AS decimal(9, 4)) / NULLIF(sm.PulseCount, 0)                                  AS Pulse,
        CAST(sm.SystolicSum - sm.DiastolicSum AS decimal(9, 4)) / NULLIF(sm.IncludedReadingCount, 0)   AS PulsePressure
    FROM Summary AS sm
)
SELECT
    @From                                                                     AS WindowStart,
    DATEADD(day, 6, @From)                                                    AS WindowEnd,
    a.ExcludedDate,
    a.DaysWithData,
    a.ReadingCount,
    a.IncludedReadingCount,
    a.ProtocolReadingCount,
    CAST(a.ProtocolReadingCount AS decimal(9, 4)) / 28                        AS Completeness,
    CAST(CASE WHEN a.IncludedReadingCount < 12 THEN 1 ELSE 0 END AS bit)      AS IsPreliminary,
    a.Systolic,
    a.Diastolic,
    a.Pulse,
    a.PulsePressure,
    CAST(CASE
        WHEN a.Systolic IS NULL THEN NULL
        WHEN a.Systolic >= COALESCE(tp.ElevatedSystolicFrom, 135)
          OR a.Diastolic >= COALESCE(tp.ElevatedDiastolicFrom, 85) THEN 'Elevated'
        WHEN a.Systolic < COALESCE(tp.NormalSystolicBelow, 130)
         AND a.Diastolic < COALESCE(tp.NormalDiastolicBelow, 80) THEN 'Normal'
        ELSE 'Borderline'
    END AS varchar(16))                                                       AS Classification
FROM Averages AS a
LEFT JOIN bp.ThresholdProfile AS tp ON tp.UserId = @UserId;
