-- Representative history/statistics calls for the measured user (ADR 0012). Run after 10_perf_dataset.sql.
-- STATISTICS IO/TIME give logical reads; STATISTICS PROFILE prints the actual plan operators (look for Seek vs Scan).
SET NOCOUNT ON;
DECLARE @UserId uniqueidentifier = '33333333-0000-0000-0000-000000000001';
DECLARE @Today date = '2026-12-19';
DECLARE @From30 date = DATEADD(day, -29, @Today);
DECLARE @From90 date = DATEADD(day, -89, @Today);
DECLARE @From5y date = '2021-12-20';
DECLARE @Week date = DATEADD(day, -6, @Today);

SET STATISTICS IO, TIME ON;
SET STATISTICS PROFILE ON;

PRINT '== Q1 vw_SessionAverage, 30 days';
SELECT LocalDate, Slot, Systolic, Diastolic FROM bp.vw_SessionAverage WHERE UserId = @UserId AND LocalDate BETWEEN @From30 AND @Today;
PRINT '== Q2 vw_DailyStats, 30 days';
SELECT LocalDate, Systolic, Diastolic, MorningEveningSystolicDiff FROM bp.vw_DailyStats WHERE UserId = @UserId AND LocalDate BETWEEN @From30 AND @Today;
PRINT '== Q3 vw_DailyStats, 5 years';
SELECT LocalDate, Systolic, Diastolic, MorningEveningSystolicDiff FROM bp.vw_DailyStats WHERE UserId = @UserId AND LocalDate BETWEEN @From5y AND @Today;
PRINT '== Q4 vw_Rolling, 90 days';
SELECT LocalDate, RollingSystolic, RollingDiastolic FROM bp.vw_Rolling WHERE UserId = @UserId AND LocalDate BETWEEN @From90 AND @Today;
PRINT '== Q5 fn_ProtocolWindow, last 7 days';
SELECT * FROM bp.fn_ProtocolWindow(@UserId, @Week);
PRINT '== Q6 fn_VariabilityIndices, 30 days';
SELECT * FROM bp.fn_VariabilityIndices(@UserId, @From30, @Today);
PRINT '== Q7 fn_VariabilityIndices, 5 years';
SELECT * FROM bp.fn_VariabilityIndices(@UserId, @From5y, @Today);
PRINT '== Q8 fn_Percentiles, 30 days';
SELECT * FROM bp.fn_Percentiles(@UserId, @From30, @Today);
PRINT '== Q9 fn_Percentiles, 5 years';
SELECT * FROM bp.fn_Percentiles(@UserId, @From5y, @Today);

SET STATISTICS PROFILE OFF;
SET STATISTICS IO, TIME OFF;
