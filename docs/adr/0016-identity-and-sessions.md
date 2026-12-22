# 0016 – Identity, JWT access tokens and rotating refresh tokens

## Status
Accepted (S10a).

## Decision
- ASP.NET Core Identity (EF stores, schema `auth`, Guid keys) in `BpDbContext`; the e-mail is the login name. Roles: `Admin` is seeded with a fixed id; policy `Admin` requires the role (used by the dead-letter replay endpoint, ADR 0021). Granting the role is an operator action on the database.
- Access token: HS256 JWT, 10 minutes (`Jwt:AccessTokenMinutes`), claims `sub`, `jti`, `stamp`, `role`. Issuer, audience and signing key come from configuration; the host refuses to start outside Development without a key of at least 32 bytes. In Development a missing key becomes a random per-process key, so no secret is ever committed. Each request checks the `stamp` claim and lockout against the account row (one PK lookup), so deletion, lockout and e-mail change take effect immediately.
- Refresh token: 256-bit random value in an HttpOnly, Secure, SameSite=Strict cookie scoped to `/api/auth`; only its SHA-256 is stored. Every refresh rotates it inside a family; a token that was already used (or that loses the atomic `UsedAtUtc IS NULL` update) revokes the whole family. Lifetime 7 days per token, 30 days per family (`Auth:*`). `refresh` and `logout` also require the header `X-BP-CSRF: 1`. CORS allows credentials only for the explicit origins.
- Passwords: PBKDF2 (Identity v3, 210 000 iterations), 12–128 characters, at least 5 distinct, not the e-mail; no composition rules (NIST 800-63B). Lockout after 5 failures for 15 minutes.
- No user enumeration: unknown user, wrong password and locked account give the same 401 and burn one hash; registering an existing e-mail answers the same 202 as a new one. Cost: a user who mistypes the e-mail at registration learns nothing until login fails; acceptable until e-mail confirmation exists (needs the messaging sessions).
- Auth routes have their own per-IP limit (10/min). Behind a reverse proxy, forwarded headers must be configured or all clients share one bucket.
- `DevAuth` is registered only in Development and only with `DevAuth:Enabled=true`; it coexists with Bearer, selected by the `Authorization` scheme.
- E-mail change needs the current password (the e-mail is the login) and rotates the security stamp.

## Alternatives
Hashing with BCrypt (Identity's PBKDF2 is within OWASP guidance and needs no extra package); refresh token in `localStorage` (readable by any XSS); stateless refresh tokens (no reuse detection).

## Consequences
Logout revokes the refresh family only; an access token already issued lives up to 10 minutes. Email verification and password reset are not implemented.
