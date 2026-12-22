# Detector comparison: rules vs ML.NET on short series

Spec 3.3 asks for a comparison of the detectors on the same data: "rules vs ML.NET on a small series". This document
describes the endpoint that produces the comparison, the experiment that was run with it, the raw results and what
they do and do not show. It is an engineering observation on seven synthetic series, not a clinical validation.

## Endpoint

`GET /api/analysis/detector-comparison?from=yyyy-MM-dd&to=yyyy-MM-dd` (authenticated, scoped to the caller).

- One grouped query over `bp.Alert` (`WHERE UserId = @u AND WindowTo BETWEEN @from AND @to AND Status <> Superseded`,
  `GROUP BY WindowTo, DetectorId, Severity`). No per-day or per-detector queries.
- The range uses the same bounds as the statistics endpoints (`Stats:MaxRangeDays`, 1827 days; ordered; 400 with
  `stats.range_inverted`, `stats.range_too_long`, `stats.date_out_of_range`).
- **A "day" is the last day of an alert's window** (`WindowTo`), i.e. the day on which the detector reports the
  finding. For `elevated-streak` that is the day the run reaches N sessions, not the first elevated day.
- **Superseded alerts are excluded** (a later analysis no longer found them). Open and Acknowledged alerts count.
- Response: `detectors` (column order), `totals` (days flagged and alerts per detector) and `days` (only days that at
  least one detector flagged; each holds, per flagging detector, the highest `severity` and the number of `alerts`).
  A day missing from `days` was flagged by nobody.
- `missing-slot` (BR-12) has no column: it produces reminders (S08), not alerts.
- The endpoint reports alerts only. It cannot tell "the detector found nothing" from "the detector had too little data
  and returned `InsufficientData`" (BR-9), nor from "the detector was never run" (the ML detectors run only in the
  Worker).

Example, `single-spike` (full response):

```json
{
  "from": "2026-09-21", "to": "2026-12-19",
  "detectors": ["critical-threshold", "elevated-streak", "jump-vs-baseline", "mlnet-spike", "mlnet-changepoint"],
  "totals": [
    { "detectorId": "critical-threshold", "daysFlagged": 0, "alerts": 0 },
    { "detectorId": "elevated-streak", "daysFlagged": 0, "alerts": 0 },
    { "detectorId": "jump-vs-baseline", "daysFlagged": 1, "alerts": 1 },
    { "detectorId": "mlnet-spike", "daysFlagged": 1, "alerts": 1 },
    { "detectorId": "mlnet-changepoint", "daysFlagged": 1, "alerts": 1 }
  ],
  "days": [
    { "date": "2026-11-22", "detectors": {
        "jump-vs-baseline": { "severity": "warning", "alerts": 1 },
        "mlnet-changepoint": { "severity": "info", "alerts": 1 },
        "mlnet-spike": { "severity": "info", "alerts": 1 } } }
  ]
}
```

Example, `level-shift` (full response):

```json
{
  "from": "2026-09-21", "to": "2026-12-19",
  "detectors": ["critical-threshold", "elevated-streak", "jump-vs-baseline", "mlnet-spike", "mlnet-changepoint"],
  "totals": [
    { "detectorId": "critical-threshold", "daysFlagged": 0, "alerts": 0 },
    { "detectorId": "elevated-streak", "daysFlagged": 1, "alerts": 1 },
    { "detectorId": "jump-vs-baseline", "daysFlagged": 4, "alerts": 5 },
    { "detectorId": "mlnet-spike", "daysFlagged": 0, "alerts": 0 },
    { "detectorId": "mlnet-changepoint", "daysFlagged": 1, "alerts": 1 }
  ],
  "days": [
    { "date": "2026-09-26", "detectors": { "jump-vs-baseline": { "severity": "info", "alerts": 1 } } },
    { "date": "2026-11-02", "detectors": { "mlnet-changepoint": { "severity": "info", "alerts": 1 } } },
    { "date": "2026-11-05", "detectors": { "jump-vs-baseline": { "severity": "warning", "alerts": 1 } } },
    { "date": "2026-11-06", "detectors": {
        "elevated-streak": { "severity": "warning", "alerts": 1 },
        "jump-vs-baseline": { "severity": "warning", "alerts": 2 } } },
    { "date": "2026-11-07", "detectors": { "jump-vs-baseline": { "severity": "warning", "alerts": 1 } } }
  ]
}
```

## Method

- **Data:** the seven synthetic scenarios of `tools/BpBastion.SeedGenerator` (`docs/seeding.md`), default seed, 90
  consecutive days ending 2026-12-19, two sessions per day, two readings per session. One run per scenario: there is
  one random draw per scenario, so every count below is a single sample.
- **Procedure per scenario** (`tools/detector-comparison/compare.ps1`): `POST /api/dev/seed?scenario=<name>` (replaces
  the dev user's data and runs the three rule detectors synchronously), `POST /api/analysis/run {"days":90}` (queues
  the two ML.NET detectors, the Worker runs them), poll the comparison until two reads three seconds apart are
  identical, store the JSON.
- **Detector settings:** defaults of the repository at commit `a400340` (streak length 3; jump: 14-day baseline, 7
  sessions minimum, |z| >= 2.5, SD floor 2 mmHg, absolute deviation >= 15 mmHg; ML: IID spike 99.9 %, IID change
  point 95 %, warm-up 30 days, see ADR 0015 and ADR 0025). Nothing was tuned for this experiment.
- **Ground truth** exists only for three scenarios, because the generator plants exactly one event there:
  `single-spike` (morning session on day 62 = 2026-11-22, about 161/101), `critical-reading` (evening session on day
  70 = 2026-11-30, first reading 189/111) and `level-shift` (step from 121/76 to 143/90 on day 45 = 2026-11-05).
  Dates are one day later than in `docs/seeding.md` because that table uses the last day 2026-12-18. For the other
  four scenarios no event is planted, so any alert there is an "unplanted" alert; whether it is wrong is a judgement
  (see the notes per detector).
- **Reading the matrices:** `I`/`W`/`C` = Info/Warning/Critical severity, `xN` = N alerts that day, `.` = nothing.

## Reproduce

Infrastructure and processes as in "How to run" of S06b in `docs/progress-log.md` (SQL Server, RabbitMQ, Mailpit, the Api and
the Worker, both in Development). The Api needs a higher limit for the ML run endpoint, because seven runs exceed the
default 3 per 10 minutes:

```powershell
$env:RateLimiting__AnalysisRun__PermitLimit = '50'   # before starting the Api
dotnet run -c Release --project src/BpBastion.Api --no-launch-profile --urls http://127.0.0.1:5103
```

Then, in a second shell (this replaces the DevAuth user's data):

```powershell
New-Item -ItemType Directory -Force out | Out-Null
pwsh -NoProfile -File tools/detector-comparison/compare.ps1 -Out out
node tools/detector-comparison/render.mjs out
```

The seed dates depend on the day the seed runs (last day = yesterday in the user's zone); the scenario values do not.
The "injected" markers in `render.mjs` are for 2026-12-19 as the last day; for another date adjust them.
Results are deterministic for the rule detectors; ML.NET results depend on the loaded window (ADR 0025), which is the
same here (90 days), so a re-run on the same dates is expected to reproduce them.

## Results

Output of `render.mjs` from the run described above (last row: days flagged / alerts).

### stable (nothing planted)

| Day | critical | streak | jump | ml-spike | ml-change |
|---|---|---|---|---|---|
| 2026-10-29 | . | . | . | . | I |
| 2026-12-18 | . | . | . | . | I |
| **days / alerts** | 0 / 0 | 0 / 0 | 0 / 0 | 0 / 0 | 2 / 2 |

### single-spike (planted: 2026-11-22)

| Day | critical | streak | jump | ml-spike | ml-change |
|---|---|---|---|---|---|
| 2026-11-22 (injected) | . | . | W | I | I |
| **days / alerts** | 0 / 0 | 0 / 0 | 1 / 1 | 1 / 1 | 1 / 1 |

### critical-reading (planted: 2026-11-30)

| Day | critical | streak | jump | ml-spike | ml-change |
|---|---|---|---|---|---|
| 2026-11-30 (injected) | C | . | W | I | I |
| **days / alerts** | 1 / 1 | 0 / 0 | 1 / 1 | 1 / 1 | 1 / 1 |

### rising-trend (nothing planted; drift 120/76 to 148/92)

| Day | critical | streak | jump | ml-spike | ml-change |
|---|---|---|---|---|---|
| 2026-10-19 | . | W | . | . | . |
| 2026-11-01 | . | W | . | . | . |
| 2026-11-03 | . | W | . | . | . |
| 2026-11-06 | . | . | . | . | I |
| 2026-11-07 | . | W | . | . | . |
| 2026-11-10 | . | W | . | . | . |
| 2026-11-18 | . | W | . | . | . |
| **days / alerts** | 0 / 0 | 6 / 6 | 0 / 0 | 0 / 0 | 1 / 1 |

### level-shift (planted: step on 2026-11-05)

| Day | critical | streak | jump | ml-spike | ml-change |
|---|---|---|---|---|---|
| 2026-09-26 | . | . | I | . | . |
| 2026-11-02 | . | . | . | . | I |
| 2026-11-05 (injected) | . | . | W | . | . |
| 2026-11-06 | . | W | Wx2 | . | . |
| 2026-11-07 | . | . | W | . | . |
| **days / alerts** | 0 / 0 | 1 / 1 | 4 / 5 | 0 / 0 | 1 / 1 |

### high-variability (nothing planted; day SD 11/7)

| Day | critical | streak | jump | ml-spike | ml-change |
|---|---|---|---|---|---|
| 2026-09-23 | . | W | . | . | . |
| 2026-09-29 | . | W | . | . | . |
| 2026-10-06 | . | . | W | . | . |
| 2026-10-07 | . | W | . | . | . |
| 2026-10-13 | . | W | . | . | . |
| 2026-11-04 | . | W | . | . | . |
| 2026-11-11 | . | W | . | . | . |
| 2026-11-17 | . | . | I | . | . |
| 2026-11-27 | . | W | . | . | . |
| 2026-11-29 | . | W | . | . | . |
| 2026-12-05 | . | . | Ix2 | . | . |
| 2026-12-07 | . | W | . | . | . |
| 2026-12-11 | . | W | . | . | . |
| **days / alerts** | 0 / 0 | 10 / 10 | 3 / 4 | 0 / 0 | 0 / 0 |

### missing-days (nothing planted; 77 of 90 days with data, a 5-day gap)

No detector raised an alert. The endpoint does not say whether the detectors found nothing or returned
`InsufficientData` for part of the series.

### Totals over the seven runs

| Detector | Alerts | Planted events found (of 3 scenarios with one) | Alerts with nothing planted |
|---|---|---|---|
| `critical-threshold` | 1 | critical-reading 1/1 | 0 |
| `elevated-streak` | 17 | not applicable (see below) | 17 (6 rising-trend, 10 high-variability, 1 level-shift) |
| `jump-vs-baseline` | 11 | spike 1/1, critical day 1/1 (as a side effect), step 1/1 (3 days) | 8 (4 high-variability, 1 stray on level-shift, 3 on the days after the step) |
| `mlnet-spike` | 2 | spike 1/1, critical day 1/1 | 0 |
| `mlnet-changepoint` | 6 | spike day and critical day flagged (as change points); step 0/1 | 4 (2 stable, 1 rising-trend, 1 level-shift) |

The "alerts with nothing planted" column counts alerts on days other than the planted day of the scenario, so it also
includes the extra jump alerts around the level-shift step (11-06, 11-07) that follow a real step. It is a count of
unplanted alerts, not a count of errors.

## Observations per detector

These are observations on seven single samples, not rates.

- **`critical-threshold`** (rule, BR-7): flagged the one critical session and nothing else. It cannot miss a value
  above the threshold or fire below it, by construction; its quality depends only on the threshold values, which
  still await physician confirmation (progress log, S01).
- **`elevated-streak`** (rule): never fired on the spike, critical or stable series, which is correct since none has
  a sustained elevated run. It fired six times on `rising-trend`, once on `level-shift` (the day after the step, as a
  consequence of the step) and ten times on `high-variability`. The seed plants no "run" event, so there is no recall
  to measure. The `high-variability` alerts are literally correct (three consecutive Elevated sessions did occur; the
  series mean is 127/81, close to the Elevated border) but they are noise-driven, so a reader would likely not want
  ten warnings in 90 days. On `rising-trend` the alerts stop on 2026-11-18, although the series keeps climbing
  afterwards: the alert is raised once per run, when the run reaches N sessions (ADR 0015), so a long elevated
  stretch produces one alert and then silence.
- **`jump-vs-baseline`** (statistics): found the planted spike on the same day as the ML detectors, also flagged the
  critical session (a 189/111 reading is a large jump too), and flagged the first three days of the level shift
  (11-05 to 11-07, five alerts) because its 14-day baseline has not caught up yet. After the 15 mmHg absolute gate
  added in S05c it raised nothing on `stable` and `rising-trend`. Unplanted: one Info alert on `level-shift`
  (2026-09-26) and four alerts on three days of `high-variability`. In `high-variability` the daily mean SD is about
  11 mmHg, so a deviation of 15 mmHg or more is a real excursion of that series, not an arithmetic error; whether it
  is a "false positive" depends on what the reader expects the alert to mean.
- **`mlnet-spike`** (ML.NET IID spike): flagged exactly the two planted single-session events and raised nothing in
  the other five series (no false positive in these seven runs). It did not flag the level shift, as designed (a
  spike detector is not meant to catch a step), and it did not flag any of the `high-variability` excursions.
- **`mlnet-changepoint`** (ML.NET IID change point): the weakest result of the five. It produced two alerts on
  `stable` (no event at all) and one on `rising-trend` (a gradual drift has no single change point, the alert is
  arguably a coarse detection of the drift but not of a "change"). It flagged the spike and critical days, which are
  not level changes either (the label "change point" is wrong there, the day is right). **It missed the planted level
  shift** on this seed: its only alert on that series is on 2026-11-02, three days before the step. ADR 0025 explains
  the mechanism (a chance alert on day 42 makes ML.NET suppress alerts for `ChangeHistoryLength` points, which covers
  the step) and reports that the step was detected on all 12 other seeds it tried; those 12 runs were not repeated
  for this document, so that figure is cited, not reproduced.

### Where rules did better, where ML did better

- **Single events and short series:** the rules need very little data (1 reading for `critical-threshold`, 3 sessions
  for the streak, 7 sessions for the jump detector) and work from the start of a series. The ML detectors need a
  30-day warm-up (ADR 0025), so on a series shorter than about a month they return `InsufficientData` and say
  nothing; I did not run a short series in this experiment, this is taken from the configuration and ADR 0025. In
  these seven runs the rules were the only detectors that reacted to the level shift, through the jump alerts
  and one streak alert, while the ML change-point detector missed it.
- **Precision on single points:** `mlnet-spike` had no unplanted alert in seven series, while `jump-vs-baseline` had
  five that are not explained by a planted event (one on `level-shift`, four on `high-variability`; the three alerts
  after the step are not counted). With one sample
  per scenario this is a difference of counts, not a significant difference.
- **What ML gives that the rules do not:** nothing in these runs. On this data ML.NET found no event that a rule
  detector had not found, and it added the stray `stable` and `rising-trend` change-point alerts. Its argument is
  structural rather than empirical: it needs no hand-written threshold or baseline length per signal, and the
  detectors work on the daily-mean series, so they can be tuned or replaced by a model trained on real data later.
  That has not been shown here.
- **Explainability:** a rule alert states the rule that fired (a threshold, a streak length, a z-score and the
  baseline). An ML alert carries a score or p-value; the reader cannot say what a different value would have changed.

## Limits and caveats

- **Synthetic data, one seed per scenario, one run each.** A single spurious alert changes a count by 100 %; none of
  the numbers above is an estimate of a rate. A fair comparison needs many seeds per scenario (ADR 0025 did that for
  the SSA-versus-IID choice, with seeds 1 to 12, but only for the ML detectors).
- **The ground truth is the generator's, not a physician's.** The seven scenarios were written by the same person who
  wrote the detectors, with the detectors in mind. Real home blood-pressure data has measurement error, white-coat
  and morning effects and missed sessions, none of which is modelled beyond the noise layers in `docs/seeding.md`.
- **No clinical validation.** Nothing here shows that an alert is clinically meaningful or that a missed one would
  have changed treatment. BR-7 values and the Elevated class are configuration, not medical advice.
- **A "day" is the window end** (see Endpoint), so a streak or a multi-day jump burst is represented by its last day,
  and two detectors flagging the same event can sit on different days.
- **Unplanted is not wrong.** The "unplanted" counts include alerts that describe real features of a noisy series.
- **Gaps in what the endpoint can show:** no per-detector "ran / insufficient data / not run" status; superseded
  alerts are hidden, so a correction-heavy history looks cleaner than it was.
- **Defaults only.** Streak length, z-score threshold, ML confidence and warm-up were not varied, so the document says
  nothing about how much tuning would change the picture. ADR 0025 deliberately does not tune on one scenario.
