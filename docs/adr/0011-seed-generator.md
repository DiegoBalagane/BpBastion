# 0011. Seed generator and Development-only seed endpoint

- Status: accepted
- Date: 2026-12-19

## Context

US-9 needs repeatable synthetic series for demos and tests (SPEC section 6). They must pass the same domain rules as real input and must never mix with real health data.

## Decision

- `tools/BpBastion.SeedGenerator` is one executable project: a **pure generator** (`ScenarioGenerator.Generate(scenario, lastDay, seed)`, no I/O, clock or global state) plus a thin CLI. It references only `BpBastion.Domain` (BR-1 ranges, BR-7 default thresholds, `Slot`).
- Own SplitMix64/Box-Muller PRNG instead of `System.Random`: the stream is fixed by our code, not by a runtime implementation.
- The CLI has two modes: print canonical CSV (for determinism checks and offline use) and `--api`, which calls `POST /api/dev/seed`.
- Writing goes through the **API endpoint**, not through one HTTP call per reading: `POST /api/readings` is rate limited (30/min), so 360 readings would take 12 minutes. The endpoint runs the real `RecordReadingHandler` in-process, so BR-1..BR-4, domain events and later pipelines apply.
- Replacement is atomic: `ITransactionRunner` (EF execution strategy + explicit transaction) wraps `IMeasurementDataPurger.DeleteAllAsync` and all inserts. No migration is needed.
- The endpoint and `DevSeedService` are registered only in Development. Elsewhere an anonymous stub answers every `/api/dev/*` request with 404; without it the global fallback policy would answer 401 and reveal that the area exists.
- Optional `user` query parameter guards against wiping another account: mismatch gives 409.
- The Api project references the generator project (a small pure assembly) so the endpoint and CLI share one implementation.

## Alternatives considered

- Per-reading HTTP writes from the CLI: closest to production traffic but slow and entangled with rate limiting; loosening the limiter for dev would add a code path to a security control.
- A separate class library for the generator: cleaner assembly boundaries, but `dotnet run --project tools/BpBastion.SeedGenerator` is the agreed entry point and the split adds a project for no behavioural gain.
- Direct SQL inserts: bypass the domain rules this seed is meant to exercise.

## Consequences

- Seed data is stamped at slot times (the handler API has no timestamp), so both readings of a session share one instant.
- Events dispatched in-process fire before the outer transaction commits; once durable consumers exist this must be revisited (outbox).
- Seed output ships in the Api assembly set, but nothing in it is reachable outside Development.
