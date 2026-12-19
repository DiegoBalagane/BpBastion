# 0015. Rule detectors, alert idempotency and when analysis runs

- Status: accepted
- Date: 2026-12-19

## Context

S05b adds the synchronous detectors of spec 3.3 (`critical-threshold`, `elevated-streak`, `jump-vs-baseline`), the `Alert` aggregate and the alert endpoints. BR-9 (minimum data), BR-13 (idempotent alerts) and BR-14 (re-analysis after a correction) shape the design.

## Decision

- **Detectors are pure domain strategies** (`IAnomalyDetector`, no I/O). Parameters are typed options (`AnalysisOptions`, section `Analysis`, code defaults, validated at startup). Each detector declares `MinimumData` (1 reading / N sessions / 7 sessions); `AnalysisService` checks it before calling and the detector checks it again, returning `InsufficientData` (BR-9).
- **A detector reports every finding in the window it is given**, not only the latest session. `AnalysisService` loads `[from - ContextDays, to]` through `IMeasurementHistory` (one Dapper batch: readings, thresholds, "older data exists") and keeps findings whose window ends in `[from, to]`. Detectors therefore see the same baseline whoever triggers the analysis, so re-running is idempotent. `ContextDays` = max(baseline days, streak length / 2 + 2).
- **Dedup key (BR-13):** `userId(N):detector:from:to:subject` (subject = slot), unique index `UX_Alert_DedupKey`. `AlertRepository.AddNewAsync` looks up existing keys in one query, inserts the rest in one batch and, on a unique violation (a concurrent analysis won), retries the alerts one by one and ignores the duplicates. It bypasses `IUnitOfWork` on purpose: `EfUnitOfWork` turns a unique violation into a 409 meant for aggregates.
- **critical-threshold:** one Critical alert per session with at least one reading at or above the user's critical thresholds (BR-7). The text carries the thresholds, never the measured values; the 112 sentence is the BR-7 wording.
- **elevated-streak:** N (default 3) consecutive recorded sessions of BR-5 class Elevated; days without data do not break a run. The alert is raised once per run, when the run reaches exactly N sessions (the preceding session exists and is not Elevated). If the preceding session is outside the loaded window and older data exists (`HistoryTruncated`), the run start is unknown and nothing is raised, so a long run cannot re-alert as the window slides. A first-ever run with no older data does alert.
- **jump-vs-baseline:** systolic only (the series the ML detectors will use). Baseline = session means of all earlier sessions dated within the previous 14 days; at least 7 of them (BR-9). z = (x - mean) / max(sample SD, 2 mmHg). The SD floor (`MinimumStandardDeviation`, my addition) keeps a near-constant baseline from turning a few mmHg into a huge z. |z| >= 2.5 flags; a rise is Warning, a drop is Info.
- **When analysis runs:** an in-process listener (`AnalysisEventListener`) for `ReadingRecorded`, `ReadingCorrected` and `ReadingRemoved` re-evaluates the changed date and the following `ContextDays`, because a changed session moves later baselines and streaks (BR-14). It runs after the commit (ADR 0007), so a failure surfaces as a 500 although the reading is stored; the next change re-runs the analysis.
- **Bulk writers suspend the listener.** The history read uses its own connection (ADR 0014); inside the dev seed's transaction it would wait on uncommitted rows. `AnalysisGate` suspends the listener for the seed's transaction and the seed runs `RunAnalysisHandler` once over the whole series after the commit. The seed purge also deletes the user's alerts (derived data).
- **Alerts API:** `GET /api/alerts?status=open|acknowledged` (newest first, hard cap 200, `alerts.invalid_status` → 400), `POST /api/alerts/{id}/acknowledge` (idempotent; foreign and unknown ids both `alerts.not_found` → 404, ADR 0009). `Evidence` is a JSON object of named numbers in an `nvarchar(2000)` column with `ISJSON` check; it is health data and appears only in the database and in API responses, never in log lines (the repository logs a count and the user id).

## Alternatives considered

- **Evaluate only the newest session on each event:** cheaper, but a backfill or a correction of an older reading would never re-evaluate the sessions after it, and the result would depend on arrival order.
- **Alert on every session of a streak:** a sustained elevated period would raise two alerts a day.
- **Detect the streak start from the data only, without `HistoryTruncated`:** the window start would look like a run start and every sliding window would create a new alert for the same run.
- **Both SBP and DBP in the jump detector:** doubles the false-positive rate of a 2.5-sigma rule; DBP can be added as a second detector id.

## Consequences

- A 2.5-sigma rule on a stable series still fires by chance: the `stable` seed scenario (180 sessions) raised four jump alerts (Info/Warning). Raising the threshold or adding a minimum absolute deviation is a tuning decision for the owner.
- A level shift raises a burst of jump alerts for the first sessions after the step (the baseline has not caught up) plus one streak alert.
- **Stale alerts:** correcting or removing a reading does not withdraw an alert it caused (status is only Open/Acknowledged); the user acknowledges it. A `Superseded`/withdrawn status would need the owner's decision.
- The history batch costs 9 logical reads on `Reading`, 184 on `Session` (90 seeks) and 2 on `MeasurementDay` for 90 days; no scans.

## Amendment (S05c): jump floor and superseded alerts

- **Minimum absolute deviation.** `jump-vs-baseline` flags a session only if |z| >= 2.5 (unchanged, per spec) AND it differs from the baseline mean by at least `MinimumAbsoluteDeviation` (default 15 mmHg, 0 disables). A 2.5-sigma deviation of about 10 mmHg on a calm series is statistically unusual but clinically small. Result on the seeds: `stable` 0 alerts (was 4), `single-spike` exactly the spike day.
- **`Superseded` status.** After every completed analysis `AlertRepository.ReconcileAsync` compares the stored alerts of the analysed range with the findings: an Open alert of a detector that ran to completion, whose window ends in the range and whose dedup key was not found again, becomes Superseded; a Superseded alert found again becomes Open. Acknowledged alerts are never changed, and a detector that returned InsufficientData cannot supersede anything. Set-based `ExecuteUpdate`, scoped to the user. `GET /api/alerts?status=superseded` is accepted; the unfiltered list contains all statuses. Migration `AlertSuperseded` only widens `CK_Alert_Status` to (1, 2, 3).
- This resolves the "stale alerts" consequence above.
