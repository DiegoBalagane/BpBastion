-- bp.vw_SessionAverage: one row per measurement session (spec 5.7, BR-11).
-- The session value is the exact mean of its 1-3 readings, never rounded and never AVG(int) (ADR 0004):
-- sum / count in decimal. Callers filter by UserId and LocalDate -> range seek on UCX_vw_SessionTotals.
CREATE OR ALTER VIEW bp.vw_SessionAverage
AS
SELECT
    t.UserId,
    t.LocalDate,
    t.DayId,
    t.SessionId,
    t.Slot,                                                                          -- 1 = Morning, 2 = Evening
    CAST(t.ReadingCount AS int)                                                      AS ReadingCount,
    CAST(t.SystolicSum AS decimal(9, 4)) / CAST(t.ReadingCount AS int)                            AS Systolic,
    CAST(t.DiastolicSum AS decimal(9, 4)) / CAST(t.ReadingCount AS int)                           AS Diastolic,
    CAST(t.PulseSum AS decimal(9, 4)) / NULLIF(t.PulseCount, 0)                      AS Pulse,         -- readings with a pulse only
    CAST(t.SystolicSum - t.DiastolicSum AS decimal(9, 4)) / CAST(t.ReadingCount AS int)           AS PulsePressure  -- BR-11
FROM bp.vw_SessionTotals AS t WITH (NOEXPAND);
