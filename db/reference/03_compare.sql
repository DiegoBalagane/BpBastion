-- Compares the S04a T-SQL objects with the independently computed expected values (02_expected.sql).
-- Run 01_dataset.sql, 02_expected.sql and this script on the same connection. Prints PASS/FAIL per object and
-- THROWs at the end if anything failed (non-zero exit with sqlcmd -b). Numeric tolerance: 1e-4.
SET NOCOUNT ON;

DECLARE @UserA uniqueidentifier = 'f1f1f1f1-0000-4000-8000-00000000000a';
DECLARE @Tolerance float = 0.0001;

DROP TABLE IF EXISTS #Results;
CREATE TABLE #Results (ObjectName sysname NOT NULL, Cases int NOT NULL, Mismatches int NOT NULL);

/* A row mismatches when a key is missing on one side, or any value pair differs:
   exactly one side NULL, or |expected - actual| > tolerance. */

-- bp.vw_SessionAverage ------------------------------------------------------------------------------------
INSERT INTO #Results
SELECT 'bp.vw_SessionAverage', (SELECT COUNT(*) FROM #ExpSessionAverage), COUNT(*)
FROM #ExpSessionAverage AS e
FULL JOIN (SELECT * FROM bp.vw_SessionAverage WHERE UserId = @UserA) AS a
    ON a.LocalDate = e.LocalDate AND a.Slot = e.Slot
WHERE e.LocalDate IS NULL OR a.LocalDate IS NULL
   OR EXISTS (SELECT 1 FROM (VALUES (e.ReadingCount, a.ReadingCount), (e.Systolic, a.Systolic),
                                    (e.Diastolic, a.Diastolic), (e.Pulse, a.Pulse),
                                    (e.PulsePressure, a.PulsePressure)) AS v (x, y)
              WHERE (x IS NULL AND y IS NOT NULL) OR (x IS NOT NULL AND y IS NULL) OR ABS(x - y) > @Tolerance);

-- bp.vw_DailyStats ----------------------------------------------------------------------------------------
INSERT INTO #Results
SELECT 'bp.vw_DailyStats', (SELECT COUNT(*) FROM #ExpDailyStats), COUNT(*)
FROM #ExpDailyStats AS e
FULL JOIN (SELECT * FROM bp.vw_DailyStats WHERE UserId = @UserA) AS a ON a.LocalDate = e.LocalDate
WHERE e.LocalDate IS NULL OR a.LocalDate IS NULL
   OR EXISTS (SELECT 1 FROM (VALUES (e.ReadingCount, a.ReadingCount), (e.SessionCount, a.SessionCount),
                                    (e.Systolic, a.Systolic), (e.Diastolic, a.Diastolic), (e.Pulse, a.Pulse),
                                    (e.PulsePressure, a.PulsePressure),
                                    (e.MorningSystolic, a.MorningSystolic), (e.MorningDiastolic, a.MorningDiastolic),
                                    (e.EveningSystolic, a.EveningSystolic), (e.EveningDiastolic, a.EveningDiastolic),
                                    (e.MorningEveningSystolicDiff, a.MorningEveningSystolicDiff),
                                    (e.MorningEveningDiastolicDiff, a.MorningEveningDiastolicDiff)) AS v (x, y)
              WHERE (x IS NULL AND y IS NOT NULL) OR (x IS NOT NULL AND y IS NULL) OR ABS(x - y) > @Tolerance);

-- bp.vw_Rolling -------------------------------------------------------------------------------------------
INSERT INTO #Results
SELECT 'bp.vw_Rolling', (SELECT COUNT(*) FROM #ExpRolling), COUNT(*)
FROM #ExpRolling AS e
FULL JOIN (SELECT * FROM bp.vw_Rolling WHERE UserId = @UserA) AS a ON a.LocalDate = e.LocalDate
WHERE e.LocalDate IS NULL OR a.LocalDate IS NULL
   OR EXISTS (SELECT 1 FROM (VALUES (e.RollingDayCount, a.RollingDayCount), (e.RollingSpanDays, a.RollingSpanDays),
                                    (e.RollingSystolic, a.RollingSystolic), (e.RollingDiastolic, a.RollingDiastolic),
                                    (e.RollingSystolicSd, a.RollingSystolicSd),
                                    (e.RollingDiastolicSd, a.RollingDiastolicSd)) AS v (x, y)
              WHERE (x IS NULL AND y IS NOT NULL) OR (x IS NOT NULL AND y IS NULL) OR ABS(x - y) > @Tolerance);

-- bp.fn_ProtocolWindow ------------------------------------------------------------------------------------
INSERT INTO #Results
SELECT 'bp.fn_ProtocolWindow', (SELECT COUNT(*) FROM #ExpProtocolWindow), COUNT(*)
FROM #ExpProtocolWindow AS e
OUTER APPLY bp.fn_ProtocolWindow(e.UserId, e.WindowStart) AS a
WHERE a.WindowStart IS NULL
   OR a.WindowEnd <> e.WindowEnd
   OR ISNULL(a.ExcludedDate, '19000101') <> ISNULL(e.ExcludedDate, '19000101')
   OR a.IsPreliminary <> e.IsPreliminary
   OR ISNULL(a.Classification, '-') <> ISNULL(e.Classification, '-')
   OR EXISTS (SELECT 1 FROM (VALUES (e.DaysWithData, a.DaysWithData), (e.ReadingCount, a.ReadingCount),
                                    (e.IncludedReadingCount, a.IncludedReadingCount),
                                    (e.ProtocolReadingCount, a.ProtocolReadingCount),
                                    (e.Completeness, a.Completeness), (e.Systolic, a.Systolic),
                                    (e.Diastolic, a.Diastolic), (e.Pulse, a.Pulse),
                                    (e.PulsePressure, a.PulsePressure)) AS v (x, y)
              WHERE (x IS NULL AND y IS NOT NULL) OR (x IS NOT NULL AND y IS NULL) OR ABS(x - y) > @Tolerance);

-- bp.fn_VariabilityIndices --------------------------------------------------------------------------------
INSERT INTO #Results
SELECT 'bp.fn_VariabilityIndices', (SELECT COUNT(*) FROM #ExpVariability), COUNT(*)
FROM #ExpVariability AS e
OUTER APPLY bp.fn_VariabilityIndices(@UserA, e.FromDate, e.ToDate) AS a
WHERE a.Status IS NULL
   OR a.Status <> e.Status
   OR a.MinimumDays <> 6
   OR EXISTS (SELECT 1 FROM (VALUES (e.DayCount, a.DayCount), (e.SystolicSd, a.SystolicSd),
                                    (e.SystolicCv, a.SystolicCv), (e.SystolicArv, a.SystolicArv),
                                    (e.DiastolicSd, a.DiastolicSd), (e.DiastolicCv, a.DiastolicCv),
                                    (e.DiastolicArv, a.DiastolicArv)) AS v (x, y)
              WHERE (x IS NULL AND y IS NOT NULL) OR (x IS NOT NULL AND y IS NULL) OR ABS(x - y) > @Tolerance);

-- bp.fn_Percentiles ---------------------------------------------------------------------------------------
INSERT INTO #Results
SELECT 'bp.fn_Percentiles', (SELECT COUNT(*) FROM #ExpPercentiles), COUNT(*)
FROM #ExpPercentiles AS e
OUTER APPLY bp.fn_Percentiles(@UserA, e.FromDate, e.ToDate) AS a
WHERE a.SessionCount IS NULL
   OR EXISTS (SELECT 1 FROM (VALUES (e.SessionCount, a.SessionCount),
                                    (e.SystolicP10, a.SystolicP10), (e.SystolicP50, a.SystolicP50),
                                    (e.SystolicP90, a.SystolicP90), (e.DiastolicP10, a.DiastolicP10),
                                    (e.DiastolicP50, a.DiastolicP50), (e.DiastolicP90, a.DiastolicP90)) AS v (x, y)
              WHERE (x IS NULL AND y IS NOT NULL) OR (x IS NOT NULL AND y IS NULL) OR ABS(x - y) > @Tolerance);

SELECT ObjectName, Cases, Mismatches, CASE WHEN Mismatches = 0 AND Cases > 0 THEN 'PASS' ELSE 'FAIL' END AS Result
FROM #Results
ORDER BY ObjectName;

IF EXISTS (SELECT 1 FROM #Results WHERE Mismatches > 0 OR Cases = 0)
    THROW 50001, 'Reference comparison FAILED for at least one object.', 1;

PRINT 'All reference comparisons PASSED.';
