# 0006. Persistence mapping and aggregate loading

- Status: accepted
- Date: 2026-12-19

## Context

`MeasurementDay` (S01) has no setters, value-object properties and children reachable only through the root. Spec 5.6 requires a temporal `bp.Reading` (BR-14), unique `(UserId, LocalDate)` and `(DayId, Slot)`, a concurrency token and a covering history index. Child-only changes (adding a reading) do not touch the root row, so a plain `rowversion` would never be checked.

## Decision

- **Mapping:** Fluent `IEntityTypeConfiguration` per type, schema `bp`. Children via backing-field navigations; `ReadingValues`/`BloodPressure` as EF *complex properties* (columns `Systolic`, `Diastolic`, `Pulse`, `Note` on `bp.Reading`); `Pulse`/`ReadingNote` via value converters; strongly typed ids via converters. The domain got private parameterless constructors on `Reading`, `ReadingValues`, `BloodPressure` solely for rehydration (EF cannot bind complex values to constructor parameters).
- **Session identity:** the domain entity has none, so `bp.Session.Id` is a shadow GUID key and `DayId` a shadow FK.
- **Ordinal:** `bp.Reading.Ordinal` (shadow, `>= 1`) keeps insertion order. `BpDbContext` assigns `max + 1` to new readings and never renumbers existing rows (renumbering would write spurious temporal history). Gaps are allowed; reads order by `Ordinal`.
- **Concurrency:** `rowversion` shadow property on `MeasurementDay`. Before saving, if only children changed, `BpDbContext` marks the root `UserId` as modified (same value) so the UPDATE carries the `RowVersion` predicate and bumps it. A stale writer gets `DbUpdateConcurrencyException`; Application will map it to 409.
- **Temporal:** only `bp.Reading` is system-versioned (`ValidFrom`/`ValidTo`, history `bp.ReadingHistory`). Edits and removals are the only events BR-14 cares about.
- **Indexes:** unique `UX_MeasurementDay_UserId_LocalDate (UserId, LocalDate) INCLUDE (Id)`; unique `UX_Session_DayId_Slot`; covering `IX_Reading_SessionId (SessionId) INCLUDE (Systolic, Diastolic, Pulse, MeasuredAtUtc, Ordinal)` for statistics. EF cannot express INCLUDE over complex-type columns, so that index is created by hand in the `InitialCreate` migration. Check constraints mirror BR-1/BR-2 and the threshold ordering, built from `PlausibleRanges`.
- **Loading:** `GetByUserAndDateAsync` is one SQL statement (`Include` → `ThenInclude`, `AsSingleQuery`). The aggregate is at most 2 sessions × 3 readings, so the join yields ≤ 6 rows with no cartesian blow-up, one round trip and one consistent snapshot. `AsSplitQuery` would add 3 round trips and a consistency gap for no gain. Default splitting behaviour is also set to `SingleQuery` explicitly.
- **Time:** instants are stored as UTC `datetime2(3)`, dates as `date`, slot times as `time(0)` (NFR-I18N).

## Alternatives considered

- Owned types for `ReadingValues`: need constructor-bindable navigations; same parameterless-constructor cost and awkward indexes.
- Flat scalar columns on `Reading` in the domain: leaks persistence shape into the model.
- `Ordinal` from list position at every save: rewrites rows and pollutes history.
- Clustered key on `(UserId, LocalDate)`: GUID v7 is not sequential for SQL Server anyway; at ~3.6k sessions per user fragmentation is irrelevant, simplicity wins.
- `AsSplitQuery`: see above.

## Consequences

The complex-property paths cannot appear in `IncludeProperties`; the hand-written index must be kept when the model's index changes. Two concurrent inserts of the same new day surface as a unique-index `DbUpdateException` (not a concurrency exception); Application must translate both to a conflict.
