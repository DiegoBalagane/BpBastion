-- Synthetic 5-year dataset for query-plan checks (ADR 0012). Deterministic, no randomness.
-- 10 users x 1826 days (2021-12-20..2026-12-19) x 2 sessions x 2 readings = 36,520 sessions / 73,040 readings.
-- The measured user is 33333333-0000-0000-0000-000000000001 (3,652 sessions); the other nine share the tables
-- so that per-user predicates have to be selective, as in production. Re-runnable: removes the perf users first.
SET NOCOUNT ON;
SET XACT_ABORT ON;

DELETE FROM bp.MeasurementDay
WHERE UserId IN (SELECT CAST(CONCAT('33333333-0000-0000-0000-', RIGHT(CONCAT('000000000000', u.n), 12)) AS uniqueidentifier)
                 FROM (VALUES (1), (2), (3), (4), (5), (6), (7), (8), (9), (10)) AS u (n));

DECLARE @Start date = '2021-12-20';
DECLARE @Days int = 1826;

WITH Ten AS (SELECT n FROM (VALUES (0), (1), (2), (3), (4), (5), (6), (7), (8), (9)) AS t (n)),
Numbers AS (SELECT a.n + 10 * b.n + 100 * c.n + 1000 * d.n AS n FROM Ten a CROSS JOIN Ten b CROSS JOIN Ten c CROSS JOIN Ten d),
Users AS (SELECT n AS UserNo FROM Numbers WHERE n BETWEEN 1 AND 10),
DayRows AS (
    SELECT u.UserNo, nb.n AS DayNo, (u.UserNo - 1) * @Days + nb.n AS GlobalDay
    FROM Users AS u
    CROSS JOIN Numbers AS nb
    WHERE nb.n < @Days
)
SELECT
    CAST(CONCAT('33333333-0000-0000-0000-', RIGHT(CONCAT('000000000000', UserNo), 12)) AS uniqueidentifier) AS UserId,
    DATEADD(day, DayNo, @Start)                                                                             AS LocalDate,
    CAST(CONCAT('00000011-0000-0000-0000-', RIGHT(CONCAT('000000000000', GlobalDay), 12)) AS uniqueidentifier) AS DayId,
    GlobalDay
INTO #PerfDays
FROM DayRows;

INSERT INTO bp.MeasurementDay (Id, UserId, LocalDate)
SELECT DayId, UserId, LocalDate FROM #PerfDays ORDER BY DayId;

SELECT
    pd.DayId,
    pd.LocalDate,
    pd.GlobalDay,
    sl.Slot,
    CAST(CONCAT('00000012-0000-0000-0000-', RIGHT(CONCAT('000000000000', pd.GlobalDay * 2 + sl.Slot), 12)) AS uniqueidentifier) AS SessionId
INTO #PerfSessions
FROM #PerfDays AS pd
CROSS JOIN (VALUES (CAST(1 AS tinyint)), (CAST(2 AS tinyint))) AS sl (Slot);

INSERT INTO bp.Session (Id, DayId, Slot)
SELECT SessionId, DayId, Slot FROM #PerfSessions ORDER BY SessionId;

-- Values: weekly and slot pattern plus a deterministic hash spread; SBP 112-146, DBP 70-93, always SBP > DBP.
INSERT INTO bp.Reading (Id, SessionId, Systolic, Diastolic, Pulse, MeasuredAtUtc, Ordinal, IsBackfilled, Note)
SELECT
    CAST(CONCAT('00000013-0000-0000-0000-', RIGHT(CONCAT('000000000000', (ps.GlobalDay * 2 + ps.Slot) * 2 + o.Ordinal), 12)) AS uniqueidentifier),
    ps.SessionId,
    118 + (ps.GlobalDay * 37 + o.Ordinal * 11) % 21 + CASE ps.Slot WHEN 1 THEN 6 ELSE 0 END,
    72 + (ps.GlobalDay * 13 + o.Ordinal * 7) % 15 + CASE ps.Slot WHEN 1 THEN 4 ELSE 0 END,
    58 + (ps.GlobalDay * 7 + o.Ordinal) % 25,
    DATEADD(minute, o.Ordinal - 1, DATEADD(hour, CASE ps.Slot WHEN 1 THEN 6 ELSE 19 END, CAST(ps.LocalDate AS datetime2(3)))),
    o.Ordinal,
    0,
    NULL
FROM #PerfSessions AS ps
CROSS JOIN (VALUES (1), (2)) AS o (Ordinal);

UPDATE STATISTICS bp.MeasurementDay WITH FULLSCAN;
UPDATE STATISTICS bp.Session WITH FULLSCAN;
UPDATE STATISTICS bp.Reading WITH FULLSCAN;

SELECT
    (SELECT COUNT(*) FROM bp.MeasurementDay) AS Days,
    (SELECT COUNT(*) FROM bp.Session) AS Sessions,
    (SELECT COUNT(*) FROM bp.Reading) AS Readings;
