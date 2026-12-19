-- Rollback of the S04a statistics objects, in reverse dependency order. Idempotent.
-- Dropping the indexed view also drops UCX_vw_SessionTotals.
DROP FUNCTION IF EXISTS bp.fn_Percentiles;
DROP FUNCTION IF EXISTS bp.fn_VariabilityIndices;
DROP FUNCTION IF EXISTS bp.fn_ProtocolWindow;
DROP VIEW IF EXISTS bp.vw_Rolling;
DROP VIEW IF EXISTS bp.vw_DailyStats;
DROP VIEW IF EXISTS bp.vw_SessionAverage;
DROP VIEW IF EXISTS bp.vw_SessionTotals;
