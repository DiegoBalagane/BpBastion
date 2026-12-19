# Seeding with synthetic data (US-9)

BP Bastion ships a deterministic generator of **synthetic** blood-pressure series for demos, manual smoke checks and
(from S13) tests. It lives in `tools/BpBastion.SeedGenerator`.

> **Real measurements never go into git.** Keep real exports only in `local-data/` (listed in `.gitignore`). Do not
> commit them, paste them into issues or use them as seeds. Everything this tool produces is synthetic.

## Scenarios

Every scenario covers **90 consecutive local days** ending on the chosen last day, with two slots per day (morning
about 07:00, evening about 20:00) and **2 readings per session**. Noise has three Gaussian layers: day, session and
reading. The morning slot sits about 3/1 mmHg above the evening one (descriptive only, BR-10). All values stay inside
the BR-1 ranges; ordinary scenarios also stay below the BR-7 defaults (SBP < 180, DBP < 110) with SBP at least 25
above DBP. Day indexes count from 0 at the first day, so the last day is index 89.

| Scenario | Shape | Expected characteristics (last day 2026-12-18) |
|---|---|---|
| `stable` | Flat baseline 122/77, day SD about 3/2 | 360 readings, mean 122/77 (class Normal), daily-mean SD about 3.3/2.4. No detector should fire. |
| `rising-trend` | Linear drift 120/76 -> 148/92 over 90 days | Mean about 136/85; first 10 days about 126/80, last 10 days about 148/92. Crosses from Normal to Elevated; trend/baseline detectors should fire late in the series. |
| `single-spike` | Stable baseline plus one morning session on day 62 (2026-11-21) at about +38/+20 | That session reads about 161/101 and 162/105 (below critical); everything else is stable. A jump-vs-baseline detector should flag exactly that day. |
| `level-shift` | 121/76 up to day 44, then 143/90 from day 45 (2026-11-04) | Means 122.5/76.4 before and 144.3/90.6 after; a permanent change point at day 45. Daily-mean SD is large (about 11.7) only because of the step. |
| `high-variability` | Baseline 126/80 with day SD 11/7 and session/reading SD 4 | Mean about 127/81, daily-mean SD about 11.2/8.3. Variability (SD/CV/ARV) is high without a trend or step. |
| `missing-days` | Stable baseline with omissions: days 30-34 are always missing (a 5-day gap) plus random whole days (8 %) and single sessions (7 %) | 77 of 90 days have data, 145 of 180 sessions, 290 readings. Exercises BR-6 completeness, BR-8 insufficient-data and the `missing-slot` logic. |
| `critical-reading` | Stable baseline plus one critical evening session on day 70 (2026-11-29) | First reading 189/111 (SBP >= 180 and DBP >= 110, BR-7), re-measure 176/105 (below). Exactly one reading is critical. |

Figures are for the default seed and the last day above; a different last day shifts dates but not values.

## Determinism

The generator is a pure function of `(scenario, last day, seed)`. It uses its own SplitMix64 + Box-Muller code (not
`System.Random`), so a seed gives the same data on any host or .NET release. The default seed is `20260101`; it is
combined with the scenario name so scenarios do not share a random stream. Output order is date, slot, reading order.

## Running it

Print a scenario as CSV (no network, no database). Pin `--end` to compare runs; the default last day is yesterday on
the machine's clock:

```powershell
dotnet run --project tools/BpBastion.SeedGenerator -- --list
dotnet run --project tools/BpBastion.SeedGenerator -- --scenario level-shift --end 2026-12-18 --out level-shift.csv
```

CSV columns: `date,slot,time,systolic,diastolic,pulse` (local date and wall-clock time of the user).

Write a scenario into a running **Development** API (`ASPNETCORE_ENVIRONMENT=Development`, see "How to run" in
`CLAUDE.md`):

```powershell
dotnet run --project tools/BpBastion.SeedGenerator -- --scenario level-shift --user 11111111-1111-1111-1111-111111111111 --api http://localhost:5103
```

`--user` is optional. The dev identity is fixed by `DevAuth:UserId` on the server (ADR 0009), so the flag cannot choose
a user; it is a guard: the API answers `409 dev_seed.user_mismatch` and changes nothing when the id differs.

The same operation without the CLI (`api.http` has the request):

```powershell
Invoke-RestMethod -Method Post -Headers @{ Authorization = 'DevAuth' } 'http://localhost:5103/api/dev/seed?scenario=stable'
```

## What `POST /api/dev/seed?scenario=<name>` does

- Exists **only in Development**. In any other environment `/api/dev/*` answers `404` (the endpoint and its service are not
  registered).
- In **one transaction** it deletes all of the dev user's measurement days (temporal history keeps the old readings in
  `bp.ReadingHistory`), then records every generated reading through the real `RecordReadingHandler`. The series ends
  yesterday in the user's time zone. Any failure rolls the whole replacement back.
- Settings are untouched. Only that user's data is replaced; there is no scenario that appends.
- Responds `200` with scenario, user, date range, `daysReplaced` and `readingsWritten`. Check the result with
  `GET /api/days/{date}` (for example the last day and the anchor days in the table).
- Timestamps follow the API rule (ADR 0010): readings of a past day are stamped at the slot time and flagged
  `isBackfilled`, so the minute offsets in the CSV are not stored. The two readings of a session share a timestamp.
- Subject to the per-user write rate limit, so one call per 30 s window is plenty.

## Limits

- No test project yet; S13 adds tests for determinism and shape.
- In-process domain events fire after each reading's save, inside the seeding transaction. Once durable consumers
  exist (outbox), seed through them or disable them for dev seeding.
