# 0025 - ML.NET detectors, gap policy and the analysis batch

Status: accepted (S09a)

## Context

Spec 3.3 lists two ML.NET detectors on the daily mean systolic series (`mlnet-spike`, `mlnet-changepoint`, minimum data = a training window, default 30 days), spec 5.4.D runs them in a nightly Quartz batch and on demand through the queue `analysis-batch`. The material is meant for a comparison "rules vs ML.NET on a small series", so the honest behaviour of the detectors matters more than a tidy result. Constraints that shape the design: the Domain has no package references (ADR 0001), alerts must stay idempotent under re-analysis (BR-13) whichever window an analysis is run on, the batch must not issue a query per user, and an ML.NET `MLContext` must not be shared between consumer invocations.

## Decisions

1. **Where the code lives.** `IStreamScorer` (Domain) is the port to the two ML.NET transforms; `MlNetStreamScorer` (Infrastructure, the only place that references Microsoft.ML) implements it. The detectors `MlSpikeDetector` / `MlChangePointDetector` are Domain classes implementing `IAnomalyDetector`: gap handling, warm-up, evidence, wording and BR-9 live there and are testable with a fake scorer in S13. The Api registers no ML detector; the Worker builds its own `AnalysisService` from the two ML detectors with `Ml.ContextDays` of context (`AnalysisService` got a second constructor taking the context days), so the synchronous rule pipeline of the Api is unchanged. Packages: `Microsoft.ML` and `Microsoft.ML.TimeSeries` 6.0.0 (MIT, no NuGet advisories at the time of writing). Like QuestPDF, their native libraries are copied to the Api output because both processes share Infrastructure; the Api never calls them.
2. **The series.** Daily mean of all readings of the day (the `vw_DailyStats` definition, ADR 0004) computed from the loaded sessions (`DailyMeanSeries`), so the detectors stay free of I/O; the evidence run on the seeds confirmed the value equals the view (11-22: 140.00 in the evidence and in `vw_DailyStats`). Only systolic, as in the spec.
3. **SSA vs IID: IID, decided by a comparison.** `DetectIidSpike` and `DetectIidChangePoint`, not the SSA variants. Method: 12 generator seeds per scenario (seeds 1-12, 90 days, scored days = indexes >= 30), plus the idempotency probe "run the same series starting 7 and 14 days later and compare the flags on the days both runs can score" (2,208 comparisons per configuration). Results (counts over the 12 seeds; `FP` = alerts that are not the planted event):

   | Spike configuration | stable FP | single-spike found (day 62) | single-spike other FP | high-variability FP | rising-trend FP | start-offset disagreements |
   |---|---|---|---|---|---|---|
   | IID 95 % / history 14 | 17 | 11/12 | 10 | 14 | 49 | 0 |
   | IID 99 % / 14 | 4 | 10/12 | 4 | 3 | 9 | 0 |
   | IID 99 % / 21 | 1 | 9/12 | 3 | 3 | 5 | 0 |
   | IID 99.9 % / 14 | 0 | 9/12 | 0 | 1 | 1 | 0 |
   | **IID 99.9 % / 21 (default)** | 0 | 9/12 | 0 | 0 | 0 | 0 |
   | SSA 99 % / window 30, season 7, history 14 | 5 | 10/12 | 3 | 4 | 2 | 4 |
   | SSA 99 % / 30 / 7 / history 7 | 19 | 10/12 | 11 | 11 | 9 | 29 |
   | SSA 95 % / 30 / 7 / 14 | 22 | 10/12 | 18 | 14 | 16 | 26 |

   | Change-point configuration | stable FP | level-shift hit in days 45-60 | level-shift FP | single-spike scenario alerts | start-offset disagreements |
   |---|---|---|---|---|---|
   | **IID 95 % / history 7 / Mixture (default)** | 4 | 12/12 | 3 | 13 | 0 |
   | IID 95 % / 7 / Power | 3 | 10/12 | 2 | 10 | 0 |
   | IID 97 % / 9 / Mixture | 1 | 9/12 | 0 | 7 | 0 |
   | IID 99 % / 9 / Mixture | 0 | 3/12 | 0 | 0 | 0 |
   | IID 90 % / 7 / Mixture | 19 | 12/12 | 10 | 22 | 0 |
   | SSA 95 % / window 30 / season 7 / history 7 | 4 | 7/12 | 2 | 10 | 10 |
   | SSA 90 % / 30 / 7 / 7 | 20 | 10/12 | 7 | 19 | 53 |

   IID wins on the criterion that decides the design: its verdict depends only on the preceding p-value history, so it is identical (0 disagreements) however the loaded window starts, while SSA, which trains on the first window of the stream it is given, flips flags when the window slides (up to 76 of 2,208) and would make alerts flap between Open and Superseded on the nightly sliding window. SSA also needs more parameters (training window, seasonality) with 7 vs 14 giving visibly different answers on the same data. SSA was also unstable on short series: before its training window is complete it already raises alerts (day 17 and 22 on `stable`), which is why the first `TrainingWindowDays` points of any series are never flagged here. Defaults were chosen as the point with no alerts on `stable`, `high-variability` and `rising-trend` at the same detection rate as the neighbours, not to make one seeded scenario pass; the default scenario seed is a different draw from seeds 1-12 and is reported separately below.
4. **Warm-up and BR-9.** `MlDetectionOptions.TrainingWindowDays` (30): the minimum number of days with data, the number of leading points of a series that only fill the history (never flagged), and the days of context loaded before the evaluated range (`ContextDays`), so day D is judged against the same 30 preceding days whichever range the run asks for. `PValueHistoryLength` and `ChangeHistoryLength` must not exceed it (validated at start-up), otherwise a finding would depend on where the loaded series starts. Below the window the detector returns `InsufficientData` (no alert, counted in the run summary).
5. **Missing days.** Documented in `DailyMeanSeries`, nothing is silent. A gap of up to `MaxGapDays` (3) consecutive missing days is bridged by linear interpolation between its neighbours; every interpolated point is flagged, never reported as a finding, and counted in each finding's evidence (`interpolatedDaysInSegment`, `interpolatedDaysInHistory` = interpolated days among the history the point was judged against, `segments`). A longer gap splits the series into segments that are scored independently: the level after a long pause says nothing about the level before it, and because the IID verdict depends only on local history, findings before a gap stay exactly as they were when the gap appears later (no withdrawn alerts). A segment shorter than the warm-up can never produce findings; the cost is that after a long pause a detector needs 30 new days before it speaks again, and a finding that lies in the first 30 days of a segment that is created by deleting data later is withdrawn (Superseded) by the next reconciliation. Drill on `single-spike`: removing 4 consecutive days 3 weeks before the spike splits the series, and both findings of the spike day became Superseded.
6. **Severity and wording.** Both detectors report `Info`: the rule detectors carry the clinical severity, the ML findings are advisory. Templates carry parameters, not values (the measured mean is in the evidence). Change-point text says "possible" because ML.NET also fires on a lone outlier.
7. **Evidence** (named decimals): `dailyMeanSystolic`, `score`, `pValue`, `confidence`, `historyLength`, `trainingDays`, `segmentDays`, `segments`, `interpolatedDaysInSegment`, `interpolatedDaysInHistory`, and for the change point `previousMean` and `shift`. Dedup key (BR-13) is the usual `user:detector:day:day`; evidence of an alert that already exists is not refreshed on re-analysis (S05b behaviour).
8. **Batch and on-demand flow.** Contract `RunMlAnalysis(RequestId, UserId, From, To, Trigger)` (ids and dates only; carries the user id, so the existing outbox erasure covers it), queue `analysis-batch` (prefetch 4, concurrency 2, the S06a resilience pipeline, on the replay allowlist). `MlAnalysisBatchJob` (Quartz, daily at `Analysis:Ml:Batch:HourUtc`, default 03:00 UTC, misfire = fire once on start-up because the work is idempotent) calls `IMlBatchCandidates` once: `SELECT UserId FROM bp.vw_DailyStats WHERE LocalDate BETWEEN ... GROUP BY UserId HAVING COUNT(*) >= 30 AND MAX(LocalDate) >= range start` (one scan of the indexed view, 16 logical reads for 4 users), then `IMlAnalysisDispatcher` writes the commands to the bus outbox in chunks of `ChunkSize` (200) per SaveChanges. No per-user query in the batch; the per-user work (one `MeasurementHistory` batch, one alert lookup, one insert) is in the consumer. `POST /api/analysis/run` (optional body `{ "days": n }`, default `Analysis:Ml:EvaluationDays` = 30, at most 365) answers 202 with the request id and the range after writing one command for the authenticated user (the body cannot name another user) to the bus outbox; its own rate-limit policy: 3 per 10 minutes per user (`RateLimiting:AnalysisRun`). The range is the last `days` ending tomorrow (UTC), so every time zone's "today" is inside it.
9. **Idempotency and reconciliation.** The consumer calls the existing `RunAnalysisHandler`: new alerts are inserted by dedup key, Open alerts of the ML detectors in the range that are no longer found become Superseded, Superseded ones found again reopen. New alerts raise `AlertRaised` through the consumer outbox like any other alert (e-mail verified in Mailpit).
10. **Thread safety.** `MlNetStreamScorer` is a stateless singleton: every call creates its own `MLContext` (fixed seed 1), `IDataView` and fitted transformer and returns plain structs; the detectors hold only immutable options; the consumer gets scoped services per message.

## Behaviour on the seed scenarios (default generator seed, last day 2026-12-19, 90 days, `POST /api/analysis/run {"days":90}`)

| Scenario | mlnet-spike | mlnet-changepoint | Reading |
|---|---|---|---|
| stable | none | 10-29, 12-18 | two false alarms (chance outliers of the changepoint test; the multi-seed count is 4 in 12 seeds) |
| single-spike (day 62 = 11-22) | 11-22 | 11-22 | spike found on the day; the change-point test also fires on the lone outlier |
| critical-reading (day 70 = 11-30) | 11-30 | 11-30 | both detectors flag the critical evening |
| level-shift (step at day 45 = 11-05) | none | 11-02 | **step missed**: a chance outlier on day 42 (131 mmHg daily mean) raised an alert, and ML.NET then suppresses alerts for `ChangeHistoryLength` points, which swallowed the step on days 45-46 (martingale 15,474 and 94,845, i.e. far above threshold). The only alert is the false one, 3 days before the shift. Seeds 1-12 detect the step 12 times out of 12 |
| rising-trend | none | 11-06 | one alert in a drifting series, not a change in level |
| high-variability | none | none | no false alarm despite SD 11 |
| missing-days (5-day gap on days 30-34) | none | none | series split into two segments, the second (55 days) scored |

Short series: `POST /api/analysis/run {"days":1}` loads 29 days of data (< 30) and both detectors report `InsufficientData` (Worker log: "2 detector(s) without enough data"); `{"days":2}` loads exactly 30 days and completes with nothing to score.
Nightly: the Quartz trigger was made due through `quartz.QRTZ_TRIGGERS` (misfire fire-once), the job queued 4 users with one query, the dev user's consumer run (60 days of data) produced the same two findings as the 90-day run.

## Consequences

- The detectors are advisory and noisy by nature: roughly 0.3 stray changepoint alerts per 60 scored days of a stable series and a missed step when a false alert precedes it within `ChangeHistoryLength` days. Tuning for a better score on one scenario is deliberately not done.
- The ML.NET native libraries ship with the Api output though it never runs them (ADR 0023 accepted the same for QuestPDF).
- `bp.vw_DailyStats` is scanned by date range across users once per night; with many users add a `(LocalDate, UserId)` access path or page the query.
- Existing alerts keep the evidence they were created with.
