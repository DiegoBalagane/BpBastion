# 0012. Semantics of the T-SQL statistics objects

- Status: accepted
- Date: 2026-12-19

## Context

BR-5, BR-6, BR-8, BR-10 and BR-11 leave open what happens when days are missing. The read side (spec 5.7) needs exact definitions that the reference fixture (`db/reference/`) can check. Example numbers come from that fixture (user A, data on 2026-11-02..04, 06..10, 12, 13).

## Decision

- **Values.** A session value is the exact mean of its readings; a day value is the mean of all readings of the day (ADR 0004). Pulse means use only readings that have a pulse. Pulse pressure = mean SBP − mean DBP (BR-11). Morning − evening is descriptive only and NULL unless both slots exist (BR-10).
- **Protocol window anchor.** `fn_ProtocolWindow(@UserId, @From)` covers calendar days `[@From, @From + 6]`. The caller chooses the anchor (the start of the user's protocol week, or `today − 6` for "last 7 days").
- **First day excluded (BR-6) = the first day with data in the window** (`DENSE_RANK() = 1`), not the calendar day `@From`. A first measuring day reads higher whether it falls on day 1 or day 2 of the window. Example: anchor 11-05 (no data) → 11-06 excluded; 11-07..10 give 14 readings, SBP 126.29 / DBP 80.14 → Borderline. If only one day has data, nothing is left: averages and class are NULL.
- **Completeness** = readings counted over all 7 days (the excluded day included, since it is part of the protocol), at most 2 per session, / 28. Anchor 11-02: 21 readings, the 3-reading session on 11-04 counts 2 → 20 / 28 = 0.714.
- **Preliminary** = `IsPreliminary` bit, set when fewer than 12 readings are left after the exclusion. The average is still returned; the UI and report label it "wstępna". Anchor 11-02: 17 readings left → not preliminary. Anchor 11-13: 0 → preliminary.
- **Home-average class (BR-5)** is computed in the window on the exact average, using `ThresholdProfile` or the domain defaults (130/80, 135/85), Elevated checked first (same as `BloodPressureClassifier`).
- **Variability (BR-8).** Computed over daily means of days with data in `[@From, @To]`. SD is the sample SD (`STDEV`), CV = SD / mean × 100. With fewer than 6 days with data, `Status = 'InsufficientData'` and every index is NULL. Example: 11-02..07 = 5 days → InsufficientData; 11-02..08 = 6 days → Ok.
- **ARV = mean |x(i) − x(i−1)| over consecutive days with data** (`LAG` skips gaps). Example, SBP daily means 11-02..13: steps 14, 0.5, 1.5, 1.5, 8, 13.5, 9.5, 11.5, 8.5 → 68.5 / 9 = **7.61**.
- **Rolling (`vw_Rolling`)** = `ROWS 6 PRECEDING` over days with data (the last 7 measured days, each day weighted equally). `RollingSpanDays` exposes the calendar span: on 11-12 the frame 11-04..12 holds 7 days over 9 calendar days.
- **Percentiles** use session values (`PERCENTILE_CONT`, linear interpolation). Example 11-02..13, 18 sessions: SBP P10/P50/P90 = 122.4 / 129 / 138.3.
- Inline TVFs always return exactly one row (zero counts, NULL values) so callers never branch on "no row".

## Alternatives considered

- Exclude the calendar day `@From` even if empty: with a skipped first day, the high first measuring day would count.
- ARV only over calendar-adjacent pairs: the same data gives 55.5 / 7 = 7.93 and drops 2 of 9 steps. With sparse home data that loses too much. Time-weighted ARV (ABPM practice) needs regular sampling.
- Calendar 7-day rolling frame (`RANGE` with an interval): SQL Server does not support it. A self-join would cost more and change the spec's technique. `RollingSpanDays` makes the trade-off visible instead.
- Variability on single readings or sessions: BR-8 says "day-to-day".

## Consequences

The C# side and the S13 tests must use these definitions. ARV across long gaps includes some trend; `DayCount` and the range are returned so the UI can warn. A 30-day variant of the protocol window is not in this session (only the 7-day window from spec 5.7).
