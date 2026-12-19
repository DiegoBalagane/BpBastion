-- bp.vw_SessionTotals: INDEXED VIEW, one row per session with exact sums and counts (ADR 0012, ADR 0013).
-- Session, Reading and the temporal history carry no UserId, so a per-user date range is not contiguous in
-- any of their indexes and the optimizer scans them (measured in ADR 0013). The unique clustered index on
-- (UserId, LocalDate, Slot) makes every statistics query a single range seek. All other S04a objects read
-- this view WITH (NOEXPAND) so non-Enterprise editions use the index too.
-- Indexed-view rules: SCHEMABINDING, COUNT_BIG(*), SUM over non-nullable expressions only (hence ISNULL /
-- CASE for the optional pulse). Uniqueness follows from UX_MeasurementDay_UserId_LocalDate + UX_Session_DayId_Slot.
-- CREATE OR ALTER drops the view's indexes, so the index is (re)created below when missing: idempotent.
CREATE OR ALTER VIEW bp.vw_SessionTotals
WITH SCHEMABINDING
AS
SELECT
    d.UserId,
    d.LocalDate,
    s.Slot,
    d.Id                                              AS DayId,
    s.Id                                              AS SessionId,
    COUNT_BIG(*)                                      AS ReadingCount,
    SUM(r.Systolic)                                   AS SystolicSum,
    SUM(r.Diastolic)                                  AS DiastolicSum,
    SUM(ISNULL(r.Pulse, 0))                           AS PulseSum,
    SUM(CASE WHEN r.Pulse IS NULL THEN 0 ELSE 1 END)  AS PulseCount
FROM bp.MeasurementDay AS d
INNER JOIN bp.Session AS s ON s.DayId = d.Id
INNER JOIN bp.Reading AS r ON r.SessionId = s.Id
GROUP BY d.UserId, d.LocalDate, s.Slot, d.Id, s.Id;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes
               WHERE object_id = OBJECT_ID(N'bp.vw_SessionTotals') AND name = N'UCX_vw_SessionTotals')
    CREATE UNIQUE CLUSTERED INDEX UCX_vw_SessionTotals
        ON bp.vw_SessionTotals (UserId, LocalDate, Slot);
