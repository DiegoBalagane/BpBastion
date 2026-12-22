# 0034 – Coverage gate on merged reports

- Status: accepted
- Date: 2026-12-22

## Context

Six .NET test projects each write their own Cobertura file, and they overlap: `Infrastructure` is covered partly by the
integration suite and partly by the messaging suite. No single file shows the coverage of a production project, and
adding the percentages up would count lines twice. CI ran the tests without collecting coverage, so a large untested
addition would have gone unnoticed.

## Decision

- `tools/coverage-gate/merge.mjs` merges the reports line by line (a line is covered when any suite hit it), prints one table
  per production project and fails when a minimum is missed. It has no dependencies; Node is on the CI runners.
- Not counted, because it is not application logic: EF migrations, compiler-generated files under `obj/`, `Program.cs`
  wiring and everything outside `src/`. On the web side: tests, the generated OpenAPI types and `main.tsx`.
- Backend gates: 85 % of lines overall and 90 % for `BpBastion.Domain` (NFR-TEST). Web gates: 85 % of lines, 75 % of
  branches (`web/vite.config.ts`). The gates sit a few points below the measured values (see the README), so they catch a
  real drop and not a refactoring of ten lines.
- The step runs in an explicit `bash` shell. The default shell of a `run` step has no `pipefail`, and `| tee` would then
  hide a failed gate.

## Alternatives

- **ReportGenerator:** does the same and draws HTML, but is one more tool to pin and update for a sum of lines.
- **`/p:Threshold` of coverlet.msbuild:** works per test project, so it cannot see merged coverage.
- **No gate, report only:** coverage would again depend on somebody looking.

## Consequences

Coverage is a floor, not a goal: it says a line ran, not that a wrong result would be noticed. That part is covered by the
mutation checks recorded in `docs/traceability.md` and ADRs 0030–0033. Raise the minimum when the measured value has moved up
for good; do not lower it to merge a change.
