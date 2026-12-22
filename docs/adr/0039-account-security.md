# 0039. E-mail confirmation, password reset, two-step verification and operator commands

- Status: accepted
- Date: 2026-12-22
- Amends ADR 0016 (auth) and ADR 0035 (e-mail change).

## Context

ADR 0016 left accounts unconfirmed, without a password reset or a second factor, registration open, and the Admin role
granted by hand in SQL.

## Decision

**E-mail links.** Own table `auth.AccountToken` holds SHA-256 hashes, purpose, expiry and use time: single use,
confirmation and e-mail change 24 h, reset 60 min, at most 5 per hour per account and kind. The Api stores a pending row
without a hash and writes `AccountEmailRequested` (ids only) to the outbox; the Worker generates the token when it sends
the mail, so no secret passes through RabbitMQ. The token sits in the URL fragment. The link base is `App:PublicBaseUrl`,
never a request header.

**No enumeration.** Register, resend and forgot-password always answer 202. An unconfirmed account fails login with the
same `auth.invalid_credentials` as a wrong password: otherwise registering somebody's address and then signing in would
tell whether an account had existed. Confirming needs the password, so an account registered on somebody else's address
does not become usable when the owner clicks the link; the owner takes it over with a password reset.

**E-mail change.** The old address stays until the link sent to the new one is used (with the password). A taken address
gets the same answer and no mail. Confirming ends every session (ADR 0035 kept the current one; the person clicking the
link need not hold it). The display name is left out of account e-mails: the recipient may not be who typed it.

**Reset** sets the password, confirms the address, lifts the lockout, rotates the security stamp, revokes every session
and every pending link. It does not turn two-step verification off.

**Existing accounts** are marked confirmed by the migration.

**Two-step verification.** TOTP through Identity's authenticator provider; 10 recovery codes stored hashed, single use.
Login takes an optional `mfaCode` and asks for it (`auth.mfa_required`) only after a correct password. Failed codes
count towards the lockout, and the counter is not reset by the password alone. A session remembers that it passed the
factor (`auth.RefreshToken.MfaVerified`). The `Admin` role claim is issued only to such a session, together with `amr`
`mfa`, and the `Admin` policy requires both. An administrator cannot turn the factor off. Optional for everybody else.

**Operator commands.** `dotnet BpBastion.Api.dll admin grant|revoke|reset-mfa --email <address>`, run on the server.
Each is written to `auth.AdminAudit` and the log (ids only) and ends the account's sessions. No HTTP surface.

**Registration** is controlled by `Registration:Enabled`, default on only in Development.

## Alternatives

- Identity's data-protection tokens: need a key ring shared by Api and Worker and a new package to persist it, and are
  not single use by themselves.
- Sending mail from the Api request: the response time would differ for existing accounts and depend on SMTP.
- A separate MFA challenge token between the two login steps: more state for no gain over asking again with the code.
- An admin HTTP endpoint for the role: a permanent attack surface for something done a few times.

## Consequences

- The TOTP secret is stored by Identity unencrypted in `auth.UserToken`: whoever reads the database can generate codes.
  Encrypting it needs a managed key; not done.
- A TOTP code can be used again within its time window (Identity keeps no last-used step).
- Unconfirmed accounts are never removed.
- The old address is not notified of an e-mail change.
- Response times of resend/forgot differ slightly between existing and unknown addresses (one insert); the per-IP limit
  bounds probing.
- Existing administrators lose the role claim until they enable two-step verification.
- An erased account loses its audit rows with it.
