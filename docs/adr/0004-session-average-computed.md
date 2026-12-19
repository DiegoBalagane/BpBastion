# 0004. Session and day averages are computed, not stored

- Status: accepted
- Date: 2026-12-19

## Context

The value of a session is the mean of its 1–3 readings (glossary); BR-5 classifies averages with exact boundaries (`< 130`, `≥ 135`); BR-11 needs pulse pressure per session and per day. Readings can be corrected or removed (BR-14).

## Decision

- `MeasurementSession.Average` and `MeasurementDay.Average` are **computed properties** returning `BloodPressureAverage`, never persisted state in the aggregate.
- The mean is **exact `decimal`, unrounded**; classification runs on the exact value (129.5 → Normal, 134.5 → Borderline). Rounding happens only in presentation.
- The day average is the mean of **all readings** of the day (not the mean of session means).
- Pulse mean uses only readings that carry a pulse; `null` if none.
- `RowVersion` is not modelled in the Domain; Infrastructure maps it as a shadow concurrency token.

## Alternatives considered

- Stored average column updated by the aggregate: a second source of truth that can drift after a correction.
- Rounded averages (e.g. to 1 decimal): rounding moves values across BR-5 boundaries.

## Consequences

No drift after BR-14 corrections. Events carry the average computed at raise time. The T-SQL read side must compute the same way: `AVG(CAST(x AS decimal(9,4)))`, never `AVG(int)` (integer division), and must not round before classifying.
