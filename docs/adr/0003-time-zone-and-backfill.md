# 0003. Time zone handling for future and backfill checks

- Status: accepted
- Date: 2026-12-19

## Context

BR-4 forbids readings from the future (5 min clock tolerance) and flags past readings as `IsBackfilled`. A `MeasurementDay` is the user's *local* day (NFR-I18N), the database stores UTC and the user's zone is an IANA id. The Domain must stay framework-free, do no I/O and never read the system clock directly.

## Decision

- `MeasurementDay.RecordReading` receives the **UTC instant** (`DateTimeOffset measuredAt`, normalised to UTC), an injected `TimeProvider` and the user's **`TimeZoneInfo`**.
- **Application resolves** the IANA id to `TimeZoneInfo` (an OS time-zone database lookup, i.e. I/O). The Domain only does the pure BCL conversion `TimeZoneInfo.ConvertTime`.
- The aggregate enforces, in order: `measuredAtUtc ≤ now + 5 min` (`measurement.reading_in_future`); the local date of the instant equals `LocalDate` (`measurement.reading_outside_day`). Together these make a future day impossible.
- `IsBackfilled = LocalDate < today`, where `today` is the local date of `clock.GetUtcNow()` in the user's zone. A late entry on the same local day is not backfilled.

## Alternatives considered

- Application passes `DateOnly localDate` and `DateOnly today`: hides the tolerance rule (an instant concept) in the caller and lets an inconsistent instant/date pair reach the aggregate.
- Domain resolves IANA ids itself: OS-dependent lookup inside the Domain; on Windows with `InvariantGlobalization` IANA lookup needs ICU.
- A `TimeProvider` subclass whose `LocalTimeZone` is the user's zone: implicit; passing `TimeProvider.System` would silently use the server zone.

## Consequences

The user's zone is an explicit argument, so it cannot be forgotten. Application must load the zone from Settings before recording. Readings taken after local midnight belong to the next day (an "Evening" session at 00:30 must be recorded on that next day).
