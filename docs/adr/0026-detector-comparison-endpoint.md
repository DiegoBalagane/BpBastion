# 0026. Detector comparison endpoint

- Status: accepted
- Date: 2026-12-20

## Context

Spec 3.3 wants a function that shows which detectors flagged which days, as material for comparing rules with ML.NET on
a small series. Alerts already carry `DetectorId`, severity, status and a window (`WindowFrom`..`WindowTo`).

## Decision

`GET /api/analysis/detector-comparison?from&to` answers from one grouped query over `bp.Alert`
(`GROUP BY WindowTo, DetectorId, Severity`, user-scoped, range bounded by `Stats:MaxRangeDays`, same validation as the
statistics endpoints). The rest is folded in memory: the response lists only flagged days, each with the highest
severity and the alert count per detector, plus per-detector totals.

- **A day is `WindowTo`**: the day the detector reports the finding. A streak or a jump burst is one day, the day it
  fires; a window is not expanded into several days because that would make a three-session streak look like three
  independent findings.
- **Superseded alerts are excluded** because they were withdrawn by a later analysis; Open and Acknowledged count.
- Columns are the five alert-raising detectors in a fixed order, then any other id found in the data. `missing-slot`
  has no column (it sends reminders, not alerts).
- Sparse `days` instead of one row per day keeps a five-year range small.

## Alternatives considered

- Expand each alert over its whole window: overstates multi-day windows and hides which day the detector fired on.
- One row per day for the whole range: up to 1827 mostly empty rows per call.
- A per-detector "ran / insufficient data / not run" status: needs a run log that does not exist (the detectors
  persist only alerts). Not added; noted as a limit in `docs/detector-comparison.md`.

## Consequences

The comparison can only show findings, not silence. No new table, package or migration. Evidence values never leave the
database through this endpoint (no health values in the response, only dates, severity and counts).
