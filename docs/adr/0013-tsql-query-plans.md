# 0013. T-SQL query plans and the indexed view bp.vw_SessionTotals

- Status: accepted
- Date: 2026-12-19

## Context

NFR-PERF: statistics endpoints p95 < 300 ms on 5 years of one user's data. Spec 5.6 requires no table scans in the statistics queries. Measured on SQL Server 2022 CU28 (Docker) with `db/reference/perf/10_perf_dataset.sql`: 10 users × 1,826 days × 2 sessions × 2 readings (36.5k sessions, 73k readings; the measured user has 3,652 sessions). The queries are in `11_perf_queries.sql` (`SET STATISTICS IO, TIME, PROFILE`).

`bp.Session` and `bp.Reading` (temporal) carry no `UserId`/`LocalDate`. A per-user date range is therefore not contiguous in any of their indexes.

## Measurement before the fix (views joined the three tables directly)

| Query | MeasurementDay | Session | Reading |
|---|---|---|---|
| any range (30 d / 90 d / 5 y) | Index Seek `UX_MeasurementDay_UserId_LocalDate`, 3–15 reads | **Index Scan** `UX_Session_DayId_Slot`, 27–243 reads | **Index Scan** `IX_Reading_SessionId`, 78–692 reads |

With 10 % of the rows belonging to the user, hash or merge joins with scans cost less than one seek per day and per session. The cost grows with every other user, and the low read counts (27/78) only appeared because the measured user's IDs sort first and an ordered merge scan stopped early.

## Decision

Add the **indexed view `bp.vw_SessionTotals`** (`SCHEMABINDING`; per session: `COUNT_BIG(*)`, sums of SBP/DBP/pulse, pulse count) with `UNIQUE CLUSTERED INDEX (UserId, LocalDate, Slot)`. Uniqueness follows from the two existing unique indexes. Every S04a object reads it `WITH (NOEXPAND)`: Standard and Express then use the index too, and its statistics are used. The means are computed from sums and counts, which keeps them exact (ADR 0004).

## Measurement after the fix

| Query | Plan | Logical reads | CPU |
|---|---|---|---|
| vw_SessionAverage / vw_DailyStats, 30 d | Clustered Index Seek `UCX_vw_SessionTotals` | 4–5 | < 5 ms |
| vw_DailyStats, 5 y | same seek | 42–49 | 4–7 ms |
| vw_Rolling, 90 d (frame needs the user's history; only `UserId` is pushed below the window) | same seek | 42–49 | 8–12 ms |
| fn_ProtocolWindow, 7 d | seek + `PK_ThresholdProfile` seek | 4 + 0 | < 5 ms |
| fn_VariabilityIndices, 30 d / 5 y | same seek | 4–5 / 42–49 | < 1 / 7–8 ms |
| fn_Percentiles, 30 d / 5 y | same seek, sort + spool for `PERCENTILE_CONT` | 4–5 / 42–49 | 4 / 82–85 ms |

Lower read counts: the view index built over existing data (migration on a full database). Higher: the index filled row by row by the inserts (page splits). The plans hold no Table Scan and no Index Scan. Write cost: one reading insert does 22 logical reads on the view, 17 on `Reading` and < 5 ms CPU, well inside the `POST` budget (< 200 ms).

## Alternatives considered

- Denormalise `UserId`/`LocalDate` into `Session` and `Reading` with new indexes. This changes the write model and the EF mapping, and keeps two copies of the day key.
- Index hints / `FORCESEEK`: forces 5.5k seeks for a 5-year range (more reads than the scan) and is fragile.
- A summary table kept by the application or by triggers: a second source of truth that can drift after BR-14 corrections. The indexed view is kept in sync by the engine in the same transaction.

## Consequences

- `SCHEMABINDING`: a migration that alters or drops a column used by the view (`MeasurementDay.UserId/LocalDate/Id`, `Session.Id/DayId/Slot`, `Reading.SessionId/Systolic/Diastolic/Pulse`) must first drop the view and then re-create it, together with its dependants.
- DML on the three tables needs the indexed-view SET options (`QUOTED_IDENTIFIER`, `ANSI_NULLS`, `ANSI_WARNINGS`, `ARITHABORT` ON …). SqlClient (EF, Dapper) defaults satisfy them; `sqlcmd` needs `-I`, and so does `bcp` for loads.
- `vw_Rolling` reads the user's whole history (42–49 reads for 5 years). Acceptable; revisit if a user ever has decades of data.
- `fn_Percentiles` over 5 years is the most expensive call (85 ms CPU), still well under the p95 target. If needed, cache it per user and day.
