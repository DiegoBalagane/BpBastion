-- bp.vw_DailyStats: one row per user and local day (spec 5.7, BR-10, BR-11).
-- The day value is the mean of ALL readings of the day (sum of sums / sum of counts), not the mean of
-- session means (ADR 0004). Morning vs evening uses conditional aggregation; the difference is descriptive
-- only (BR-10, no threshold) and NULL unless both slots exist. LocalDate is already the user's local day:
-- no time-zone conversion at query time (ADR 0003). UserId/LocalDate predicates are pushed below the
-- GROUP BY (grouping columns) -> range seek on UCX_vw_SessionTotals.
CREATE OR ALTER VIEW bp.vw_DailyStats
AS
SELECT
    t.UserId,
    t.LocalDate,
    t.DayId,
    CAST(SUM(t.ReadingCount) AS int)                                                          AS ReadingCount,
    COUNT(*)                                                                                  AS SessionCount,
    CAST(SUM(t.SystolicSum) AS decimal(9, 4)) / CAST(SUM(t.ReadingCount) AS int)                           AS Systolic,
    CAST(SUM(t.DiastolicSum) AS decimal(9, 4)) / CAST(SUM(t.ReadingCount) AS int)                          AS Diastolic,
    CAST(SUM(t.PulseSum) AS decimal(9, 4)) / NULLIF(SUM(t.PulseCount), 0)                     AS Pulse,
    CAST(SUM(t.SystolicSum - t.DiastolicSum) AS decimal(9, 4)) / CAST(SUM(t.ReadingCount) AS int)          AS PulsePressure,
    CAST(SUM(CASE WHEN t.Slot = 1 THEN t.SystolicSum END) AS decimal(9, 4))
        / CAST(SUM(CASE WHEN t.Slot = 1 THEN t.ReadingCount END) AS int)                                   AS MorningSystolic,
    CAST(SUM(CASE WHEN t.Slot = 1 THEN t.DiastolicSum END) AS decimal(9, 4))
        / CAST(SUM(CASE WHEN t.Slot = 1 THEN t.ReadingCount END) AS int)                                   AS MorningDiastolic,
    CAST(SUM(CASE WHEN t.Slot = 2 THEN t.SystolicSum END) AS decimal(9, 4))
        / CAST(SUM(CASE WHEN t.Slot = 2 THEN t.ReadingCount END) AS int)                                   AS EveningSystolic,
    CAST(SUM(CASE WHEN t.Slot = 2 THEN t.DiastolicSum END) AS decimal(9, 4))
        / CAST(SUM(CASE WHEN t.Slot = 2 THEN t.ReadingCount END) AS int)                                   AS EveningDiastolic,
    CAST(SUM(CASE WHEN t.Slot = 1 THEN t.SystolicSum END) AS decimal(9, 4))
        / CAST(SUM(CASE WHEN t.Slot = 1 THEN t.ReadingCount END) AS int)
      - CAST(SUM(CASE WHEN t.Slot = 2 THEN t.SystolicSum END) AS decimal(9, 4))
        / CAST(SUM(CASE WHEN t.Slot = 2 THEN t.ReadingCount END) AS int)                                   AS MorningEveningSystolicDiff,
    CAST(SUM(CASE WHEN t.Slot = 1 THEN t.DiastolicSum END) AS decimal(9, 4))
        / CAST(SUM(CASE WHEN t.Slot = 1 THEN t.ReadingCount END) AS int)
      - CAST(SUM(CASE WHEN t.Slot = 2 THEN t.DiastolicSum END) AS decimal(9, 4))
        / CAST(SUM(CASE WHEN t.Slot = 2 THEN t.ReadingCount END) AS int)                                   AS MorningEveningDiastolicDiff
FROM bp.vw_SessionTotals AS t WITH (NOEXPAND)
GROUP BY t.UserId, t.LocalDate, t.DayId;
