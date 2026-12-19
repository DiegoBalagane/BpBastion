# 0009. Development authentication and fail-closed default

- Status: accepted
- Date: 2026-12-19

## Context

Every endpoint must be user-scoped (NFR-SEC) from the first write endpoint on, but JWT/Identity only arrives in S10a. Until then the API needs a way to run and to be smoke-tested without weakening the production posture.

## Decision

- A `DevAuth` authentication scheme is registered **only when the environment is Development**. A request carrying `Authorization: DevAuth` becomes one fixed user whose id comes from configuration (`DevAuth:UserId`); a request without it stays anonymous and gets 401. The identity is never read from the request, so there is nothing to spoof. Another user is exercised by starting a second instance with a different `DevAuth__UserId`.
- Outside Development a placeholder scheme authenticates nobody: every protected endpoint answers 401 (fail closed) instead of failing with a missing-scheme error.
- Default and fallback authorization policy: authenticated **and** carrying a valid `NameIdentifier` GUID. New endpoints are protected unless they explicitly opt out (only the Development OpenAPI document does).
- Handlers take `UserId` from the principal through the `CurrentUser` binder; request DTOs have no user id and strict binding rejects an unknown `userId` member.
- Reading ids in routes are resolved through a query scoped by `UserId`. Another user's reading is indistinguishable from a missing one: both give 404 `measurement.reading_not_found` (no existence leak).

## Alternatives considered

- Authenticate every request as the dev user: simpler, but 401 could never be demonstrated and a forgotten `Development` guard would open the API.
- Accept a user id header or query parameter in Development: easy multi-user testing, but it trains clients to send identity and breaks "never from the request".
- Wait for S10a: blocks smoke checks of S03.

## Consequences

S10a replaces the scheme registration; endpoints, policy and the `CurrentUser` binder stay. A JWT `sub` must map to `ClaimTypes.NameIdentifier` (the default inbound claim mapping does).
