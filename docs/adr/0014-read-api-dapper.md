# 0014. Read API: Dapper, one batch per endpoint, range bounds

- Status: accepted
- Date: 2026-12-19

## Context

S04a delivered the statistics as T-SQL objects (ADR 0012, 0013). S04b exposes them: `GET /api/history`, `GET /api/stats/summary`, `GET /api/stats/variability` (spec 5.8). NFR-PERF: statistics p95 < 300 ms on 5 years of one user's data. The read side must not leak entities, loop over queries or trust the client for the user id.

## Decision

- **Ports and adapters.** `IHistoryQuery` and `IStatsQuery` live in Application with record read models (`StatsViews.cs`); Infrastructure implements them with Dapper (Apache-2.0 licence, free/open source) on `ReadConnectionFactory`, a scoped factory that lazily opens one `SqlConnection` per request. Its application name (`BpBastion.Read`) tags the session, so read traffic is told apart from EF traffic in engine diagnostics.
- **One round trip per endpoint.** Every endpoint is one `QueryMultiple` over one SQL batch (history: 2 result sets; summary: 6; variability: 1). Verified with an Extended Events session filtered to the application name: exactly one `sp_executesql` per HTTP request (the `sp_reset_connection` events are the pool's piggybacked reset, not extra trips).
- **User scope.** The user id is a parameter taken from `CurrentUser` (the authenticated principal); no endpoint accepts it from the request. All SQL is constant text with parameters only.
- **Bounded ranges.** `from` and `to` are required `date`s (missing or malformed → 400 `request.malformed`). Handlers validate before any I/O: dates inside 2000-01-01..2100-12-31 (`stats.date_out_of_range`), `from <= to` (`stats.range_inverted`), inclusive length <= `Stats:MaxRangeDays` (default 1827 = five years with one leap day; `stats.range_too_long`).
- **Date parameters are `date`.** A `datetime` parameter would convert the indexed column and lose the seek (ADR 0013); `ReadParameters` pins `DbType.Date`.
- **Rounding.** Values are exact in SQL and `CAST` to `decimal(9,2)` (completeness `decimal(9,4)`) only in the outermost SELECT; the domain keeps its exact values (ADR 0004).
- **History is chart-ready.** `sessions[]` = one point per session (`date`, `slot`, mean values); `days[]` = one point per measured day with the daily mean and the rolling average from `bp.vw_Rolling` (last 7 measured days, `rollingSpanDays` shows gaps; the frame may reach before `from`, which is the correct value at the start of the range).
- **Summary content.** `range`: descriptive means of all readings in the range, pulse pressure, morning-evening difference averaged over the days that have both slots (BR-10). `last7Days`: `bp.fn_ProtocolWindow` anchored at `to - 6`. `last30Days`: the same rules on `[to - 29, to]`: first day with data excluded, completeness = min(readings, 2) per session / 120, preliminary below 12 readings. `classes`: BR-5 class of every daily mean in the range (user thresholds, defaults 130/80 and 135/85). `percentiles`: `bp.fn_Percentiles` over sessions. The 7/30-day windows end at `to` and do not depend on `from`.
- **Variability.** Always 200. `status` is `ok` or `insufficientData`; with too few days the indices are `null` and `daysWithData`, `minimumDays` and `missingDays` tell the UI what is required (BR-8).
- **Caching.** The global security-headers middleware now sends `Cache-Control: private, no-store` on every response (was `no-store`), which covers all health-data responses.

## Alternatives considered

- EF Core projections: the S04a objects are views and TVFs; EF would need keyless mappings and gives no multi-result batch.
- One query per block (7 round trips for the summary): violates the one-trip rule and adds latency.
- A 30-day T-SQL function: the task forbids touching S04a; the 30-day block repeats the `fn_ProtocolWindow` rules inline instead. The duplicate is checked against the function: the same CTE with a 7-day window returned identical rows for six user/anchor combinations (including an empty window). Move it into a function in a new SQL file if a third caller appears.
- Class distribution per session or per reading: BR-5 classifies an average, so the daily mean is the smallest meaningful unit.
- 404/empty for insufficient variability data: an explicit 200 with `missingDays` is easier for the UI than an error.

## Consequences

- The 30-day SQL must follow changes of ADR 0012 by hand until it becomes a function.
- Dapper reads are not wrapped by EF's retry strategy; a transient SQL failure surfaces as a 500 and the client retries (the endpoints are idempotent).
- `history` over five years is ~740 KB of JSON (3,652 sessions + 1,826 days); the UI should request the visible window.
- Measured results are in the progress log (`docs/progress-log.md`) and reproducible with `db/reference/perf/20_read_api_load.ps1`.
