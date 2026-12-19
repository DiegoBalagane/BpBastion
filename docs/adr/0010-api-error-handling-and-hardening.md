# 0010. API error handling, logging policy and hardening

- Status: accepted
- Date: 2026-12-19

## Context

S03 exposes the first endpoints with health data. Errors must follow RFC 9457 with the stable codes of ADR 0005, nothing sensitive may leak into responses or logs (NFR-PRIV, NFR-SEC), and abuse limits are needed before a frontend exists.

## Decision

- **Result → ProblemDetails:** `Validation` → 400, `NotFound` → 404, `Conflict` → 409; `type` = `urn:bpbastion:error:{code}`, `title` = description, extension `code` (ADR 0005). Framework-level failures (401, 404 for unknown routes, 405, 415, 413) are rendered as ProblemDetails by `UseStatusCodePages`.
- **Exceptions:** one `IExceptionHandler`. Malformed/unknown/missing JSON members (`BadHttpRequestException`, thrown because `ThrowOnBadRequest = true`) → 400 `request.malformed`; `ConcurrencyConflictException` → 409 `concurrency.conflict`; anything else → 500 `server.unexpected`. Exception messages, stacks and inner exceptions never reach the response, and the log line for a 500 holds only the exception type and trace id (messages can echo request values). The framework's own exception-handler logging stays off for handled exceptions; request bodies are never logged, and EF logs at Warning.
- **Concurrency:** `EfUnitOfWork` translates `DbUpdateConcurrencyException` and unique-index violations (SQL 2601/2627, two concurrent first writes of the same day or slot) into `ConcurrencyConflictException` declared in Application, so the API stays free of EF/SQL types.
- **Strict JSON binding:** unmapped members disallowed, nulls for non-nullable members and missing constructor parameters rejected, numbers and enum integers not coerced from strings, enums as camelCase strings, property names case-sensitive.
- **Hardening:** HSTS (1 year, subdomains) and HTTPS redirection outside Development; response headers `X-Content-Type-Options`, `Referrer-Policy`, `Content-Security-Policy: default-src 'none'`, `Permissions-Policy` and `Cache-Control: no-store` (health data must not be cached); no `Server` header; request body capped at 16 KiB; CORS from `Cors:AllowedOrigins` only (exact origins, no wildcard, no credentials; none configured = no cross-origin access); fixed-window rate limit on write endpoints, per user (client address when anonymous), 30/min by default via `RateLimiting:Writes:*`, 429 ProblemDetails with `Retry-After`.
- **Time of a reading:** the request carries no timestamp (spec 5.8). A reading for today is stamped "now"; for another day it is stamped at that slot's local time and converted with the user's zone, so a future date fails BR-4 and a past one is backfilled.

## Alternatives considered

- Logging exceptions with stacks: more diagnosable, but messages from SQL/binding can contain request values; revisit with a scrubbing filter when tracing arrives (S11).
- A reverse-proxy-only rate limit: the application keeps the per-user key, which a proxy does not see.
- Optimistic-concurrency `ETag`/`If-Match` on PUT/DELETE: not in the spec; RowVersion already protects the aggregate server-side.

## Consequences

The 413 produced by Kestrel for an oversized body is a plain ProblemDetails without the `code` extension (it is rejected before the exception handler). The 30/min write limit is per process (in-memory); a multi-instance deployment needs a shared limiter.
