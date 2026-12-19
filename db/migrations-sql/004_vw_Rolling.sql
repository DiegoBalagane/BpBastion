-- bp.vw_Rolling: rolling statistics over the last 7 MEASURED days of a user (spec 5.7, ADR 0011).
-- The frame is ROWS 6 PRECEDING over days that have data, so a gap widens the calendar span;
-- RollingSpanDays exposes that span and RollingDayCount the number of days in the frame (1-7).
-- Each day weighs the same (mean of daily means). Only the UserId predicate is pushed below the window
-- functions; a LocalDate filter is applied after them, so the first rows of a filtered range still see the
-- days before the range (correct rolling values at the range start).
CREATE OR ALTER VIEW bp.vw_Rolling
AS
SELECT
    ds.UserId,
    ds.LocalDate,
    ds.Systolic,
    ds.Diastolic,
    COUNT(*) OVER (PARTITION BY ds.UserId ORDER BY ds.LocalDate
                   ROWS BETWEEN 6 PRECEDING AND CURRENT ROW)                 AS RollingDayCount,
    DATEDIFF(day,
             MIN(ds.LocalDate) OVER (PARTITION BY ds.UserId ORDER BY ds.LocalDate
                                     ROWS BETWEEN 6 PRECEDING AND CURRENT ROW),
             ds.LocalDate) + 1                                               AS RollingSpanDays,
    AVG(ds.Systolic) OVER (PARTITION BY ds.UserId ORDER BY ds.LocalDate
                           ROWS BETWEEN 6 PRECEDING AND CURRENT ROW)         AS RollingSystolic,
    AVG(ds.Diastolic) OVER (PARTITION BY ds.UserId ORDER BY ds.LocalDate
                            ROWS BETWEEN 6 PRECEDING AND CURRENT ROW)        AS RollingDiastolic,
    STDEV(ds.Systolic) OVER (PARTITION BY ds.UserId ORDER BY ds.LocalDate
                             ROWS BETWEEN 6 PRECEDING AND CURRENT ROW)       AS RollingSystolicSd,
    STDEV(ds.Diastolic) OVER (PARTITION BY ds.UserId ORDER BY ds.LocalDate
                              ROWS BETWEEN 6 PRECEDING AND CURRENT ROW)      AS RollingDiastolicSd
FROM bp.vw_DailyStats AS ds;
