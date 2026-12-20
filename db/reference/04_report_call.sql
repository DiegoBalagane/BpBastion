-- Calls bp.usp_GetDoctorReportData for the report reference cases (S07b). Output is parsed by verify_report.mjs.
-- Load 01_dataset.sql first. Case list and ranges must match verify_report.mjs.
SET NOCOUNT ON;
PRINT '##CASE R1';
EXEC bp.usp_GetDoctorReportData @UserId = 'f1f1f1f1-0000-4000-8000-00000000000a', @From = '2026-11-02', @To = '2026-11-13';
PRINT '##CASE R2';
EXEC bp.usp_GetDoctorReportData @UserId = 'f1f1f1f1-0000-4000-8000-00000000000a', @From = '2026-11-02', @To = '2026-11-04';
PRINT '##CASE R3';
EXEC bp.usp_GetDoctorReportData @UserId = 'f1f1f1f1-0000-4000-8000-00000000000a', @From = '2026-11-05', @To = '2026-11-05';
PRINT '##CASE R4';
EXEC bp.usp_GetDoctorReportData @UserId = 'f1f1f1f1-0000-4000-8000-00000000000b', @From = '2026-11-02', @To = '2026-11-13';
PRINT '##CASE R5';
EXEC bp.usp_GetDoctorReportData @UserId = 'f1f1f1f1-0000-4000-8000-00000000000a', @From = '2026-11-02', @To = '2026-11-09';
