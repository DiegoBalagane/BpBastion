# 0042. Explicit consent to processing health data

- Status: accepted
- Date: 2026-12-22
- Related: ADR 0039 (hosting, where the data goes), ADR 0038 (retention), ADR 0040 (accounts).

## Context

Other people will be able to use the application, and blood pressure is health data (GDPR art. 9). The basis chosen is
explicit consent (art. 9(2)(a)), which must be separate, provable (art. 7(1)) and as easy to withdraw as to give
(art. 7(3)). Not legal advice; a lawyer still has to confirm the basis and the wording.

## Decision

- **Record.** `auth.HealthDataConsent`: account, wording version, time given, time ended. Rows are appended, never
  rewritten except to end them; at most one is in force per account. They are exported and erased with the account.
- **Version.** `HealthDataConsentPolicy.CurrentVersion`, mirrored by `CONSENT_VERSION` in the web client, which sends
  the version it actually showed. A consent to another version does not count, so changing the constant asks everybody
  again. Change it when purposes, data or recipients change.
- **Registration** needs a separate unticked box; without the current version no account is created. The row is written
  only for an account that the request created, so nobody can consent for somebody else. A password reset that takes
  over an unconfirmed account deletes its consent: whoever typed the address was not its owner.
- **Existing accounts** get no row from the migration and are asked at their next visit.
- **Enforcement on the server.** Measurements, history, statistics, alerts, analysis and reports answer 403
  `consent.required`. Authentication reads the consent in the same query as the security stamp, so withdrawal applies to
  the next request and costs no extra round trip. Settings, two-step verification, export, deletion and the consent
  endpoints stay open.
- **Background work** stops too: the reminder procedure (`013_usp_GetMissingSlots_consent.sql`), the reminder and alert
  e-mail readers, the nightly ML candidates and the ML consumer all require a consent in force.
- **Withdrawal does not erase.** It stops processing; erasure stays the separate, explicit account deletion.

## Alternatives

- A column on `auth.User`: loses the history that is the proof of consent.
- Consent only in the web client: the API would keep accepting data.
- Blocking login without consent: the person could no longer export or delete their data.
- Erasing on withdrawal: a destructive surprise for a click that is meant to be easy.

## Consequences

- Keeping the data after withdrawal is itself processing: whether it needs a time limit after which it is erased is an
  open legal question.
- A report already being generated at the moment of withdrawal is still finished and e-mailed (seconds).
- While consent is missing no reminders are sent, and alerts that arrive for delivery are dropped, not queued.
- The retention job keeps running: it only deletes.
- The development seed endpoint and the `DevAuth` user bypass the check; neither exists outside Development.
