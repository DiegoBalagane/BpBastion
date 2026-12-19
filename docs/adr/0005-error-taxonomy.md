# 0005. Error taxonomy and stable error codes

- Status: accepted
- Date: 2026-12-19

## Context

Expected failures use the Result pattern (spec 5.3) with no external package in the Domain. The API must turn them into RFC 9457 ProblemDetails, and the Polish UI must show a message without parsing English text. Error payloads must never contain health data (NFR-PRIV).

## Decision

- `Error(Code, Description, Type)` with `ErrorType` ∈ {`Validation`, `NotFound`, `Conflict`}. Unexpected failures stay exceptions.
- `Code` is a stable, lowercase `context.snake_case` string (e.g. `measurement.session_full`, `settings.thresholds_not_ordered`) and is a public contract: never renamed, only added. Codes live in per-context catalogues (`MeasurementErrors`, `ThresholdErrors`).
- `Description` is English and developer-facing; it may cite configured limits but never user-entered values.
- API mapping: `Validation` → 400, `NotFound` → 404, `Conflict` → 409; ProblemDetails `type` = `urn:bpbastion:error:{code}`, `title` = description, extension `code` = code. The frontend localises by `code`.

## Alternatives considered

- `ErrorOr` package: external dependency in the Domain (NFR-ARCH).
- Exceptions for validation: expensive, invisible in signatures, easy to leak values into logs.
- Numeric codes: opaque in logs and in the UI translation table.

## Consequences

Adding an `ErrorType` requires updating the API mapping. Code changes are breaking changes for the frontend.
