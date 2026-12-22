# 0035. One lock per user for refresh tokens; an e-mail change ends the other sessions

- Status: accepted
- Date: 2026-12-22
- Amends ADR 0016.

## Context

Two requests with the same refresh token: the loser revoked the family, but its revocation could run before the winner
had inserted the successor, so the winner's new token usually stayed valid (39 of 40 tries in the S13e audit). An e-mail
change rotated the security stamp (access tokens died) but left every refresh token alive.

## Decision

- Rotation, logout and an e-mail change run in a transaction that first takes `sp_getapplock` on `bp-sessions:{userId}`.
  The second request therefore starts after the first one has committed: it sees the token as used and revokes the whole
  family, the successor included.
- An e-mail change revokes every family of the user except the one that asked for it. The access token carries the
  family id in a new `sid` claim for this. A token without it (DevAuth, or one issued before this change) revokes all
  families, so the user signs in again.
- A lost race therefore signs both sides out. The web client already serialises refreshes across tabs (Web Lock).

## Alternatives

- Only one transaction around consume and insert, relying on row locks: covers two requests with the same token, not a
  revocation triggered by an older token of the family, which does not wait for a row that does not exist yet.
- `SERIALIZABLE` revocation: range locks against the insert of the successor, deadlock-prone.
- Revoking all sessions including the current one: needs no claim, but logs out the person who changed the address.

## Consequences

Refresh and logout hold a transaction and wait at most 15 s for the lock (then 500). Login does not take the lock: a
login with the old address that was verified just before the change commits can still receive a session. The already
issued access token of the winner stays valid until it expires (10 minutes).
