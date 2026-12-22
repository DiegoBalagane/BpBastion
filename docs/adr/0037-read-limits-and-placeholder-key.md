# 0037. Limits for reads and the export; the example signing key is refused

- Status: accepted
- Date: 2026-12-22

## Context

The S13e audit: reads and the export had no rate limit, and the `JWT_SIGNING_KEY` of `deploy/.env.example` started a
Production host because it is long enough, although everyone can read it.

## Decision

- A global limiter counts every authenticated `GET` per user: 300 per minute (`RateLimiting:Reads`). Anonymous requests
  and other methods are not counted by it.
- `GET /api/me/export` additionally has its own policy: 5 per 10 minutes (`RateLimiting:Export`).
- Outside Development a signing key that starts with `change-me` stops the host. CI generates a random key after copying
  the example.

## Alternatives

- A named policy on each read endpoint: a new endpoint without it would be open again.
- Comparing the exact example value: the check would silently stop working when the example text changes.

## Consequences

Counters are per process and fixed windows, like the other limits. A load test against one user needs a higher
`RateLimiting__Reads__PermitLimit`. A stack that was started with the example key no longer starts until it gets a real
one; its users then sign in again.
