# Privacy (US-8, NFR-PRIV)

`GET /api/me/export` streams a JSON document of everything stored about the caller; `DELETE /api/me` (password required, transactional) removes it. Implemented by `UserDataExporter`, `UserDataEraser` and `AccountService.DeleteAccountAsync`.

## Consent and legal basis (ADR 0043)

Health data is processed on the user's explicit consent (GDPR art. 9(2)(a)): a separate box at registration, a screen for
accounts that have none, withdrawal in the settings. Version and times are stored. Without a consent in force no health
data is shown, written or analysed and no alert or reminder is sent; the data stays until the account is deleted.
The Polish privacy policy shown in the app (`/polityka-prywatnosci`, `web/src/i18n/privacy.ts`) must be kept in step with
this file. Breaches: [incident-response.md](incident-response.md).

**Open before real users** (placeholders in the policy, not legal advice): controller identity and contact, data
protection officer, a lawyer's review of the legal bases, processor agreements and EU locations (ADR 0039), transfers
outside the EEA, minimum age, log retention, whether data kept after a withdrawal needs a time limit, whether an impact
assessment (art. 35) is required.

## Rule
Any session that adds per-user data (tables, files, saga rows, outbox rows tied to a user) MUST extend the export and the delete in the same session and add the table to the registry below.

## Retention

The Worker deletes derived data once a day (ADR 0038, section `Retention`; 0 keeps it forever):

| Data | Deleted after | Setting |
|---|---|---|
| Finished report: PDF, data snapshot and the `bp.ReportSagaState` row | 90 days since it completed or failed | `Retention:ReportDays` |
| `bp.ReminderSent` rows | 30 days since the reminder was queued (at least 7) | `Retention:ReminderSentDays` |

Readings, alerts, settings and the account are kept until the user deletes the account. Copies outside the database and
the report volume (e-mails already sent, backups) are not reached.

Backups (ADR 0042, not yet deployed): database and report PDFs, encrypted with `rclone crypt` before upload to
Backblaze B2, kept 30 days (`BACKUP_KEEP_DAYS`, keep the policy in step). An erased account stays in them until they
expire, and a restore brings it back: there is no erasure list to replay, so after a restore the operator must repeat the
deletions requested since that backup.

## Registry of per-user data

| Table / store | Export section | Erased by |
|---|---|---|
| `auth.User` (e-mail, display name, hash) | `profile` (no hash) | `AccountService.DeleteAccountAsync` |
| `auth.UserRole`, `UserClaim`, `UserLogin`, `UserToken` (holds the TOTP secret) | not exported (secret); `accountSecurity.twoStepVerification` says whether it is on | cascade from `auth.User` |
| `auth.HealthDataConsent` (wording version, time given, time ended; ADR 0043) | `consents` | `DeleteAccountAsync`, cascade |
| `auth.RefreshToken` | not exported (hashes) | `DeleteAccountAsync`, cascade |
| `auth.AccountToken` (e-mail links and recovery codes: purpose, hash, pending new address, timestamps; ADR 0040) | `accountSecurity.accountTokens` (no hashes) | `DeleteAccountAsync`, cascade; expired rows of an account are removed when it asks for the next e-mail |
| `auth.AdminAudit` (operator actions on the account: action, operating-system user, time) | `accountSecurity.adminActions` (action and time) | `DeleteAccountAsync`, cascade |
| `bp.UserSettings`, `bp.ThresholdProfile` | `settings` | `UserDataEraser` (threshold rows cascade) |
| `bp.MeasurementDay`, `bp.Session`, `bp.Reading` | `readings` | `UserDataEraser` (days cascade) |
| `bp.ReadingRevision` | `readingRevisions` | `UserDataEraser` |
| `bp.Alert` | `alerts` | `UserDataEraser` |
| `bp.ReminderSent` (user id, local date, slot, due and created instants: the idempotency key of a slot reminder) | `reminders` | `UserDataEraser` |
| `bp.ReportSagaState` (report id, range, status, timestamps, failure code; storage keys) | `reports` | `UserDataEraser` (any state; later messages of a running saga are discarded, ADR 0022) |
| `bp.OutboxMessage` (undelivered `AccountEmailRequested` / `AlertRaised` / `SlotReminderDue` / `RunMlAnalysis` / report saga messages: ids, user id, dates, storage keys) | not exported (transient copy of ids already in `alerts` / `reports`; delivered rows are deleted within seconds) | `UserDataEraser` (body contains the user id) |
| Report files (rendered PDF; the data snapshot exists only between the collect and render steps) | not exported (derived from the readings and alerts already in the export; the `reports` section lists each report) | `UserDataEraser` through `IReportStorage.DeleteAllForUserAsync` (whole `{root}/{userId}` folder, before the database rows; ADR 0023) |

Not per-user: `bp.TimeZoneMap` (IANA to Windows zone names, ADR 0024), `auth.Role` (shared Admin role), `__EFMigrationsHistory`, `bp.OutboxState` and `bp.InboxState` (ids and timestamps only, no body), `quartz.QRTZ_LOCKS`/`QRTZ_SCHEDULER_STATE`.

Known gap (S06a, ADR 0018): copies of integration messages outside SQL tables the eraser owns — RabbitMQ queues (including `*_error` and `*_skipped`) and scheduled redeliveries and report saga timeouts in `quartz.QRTZ_JOB_DETAILS` / `QRTZ_TRIGGERS` (at most ~21 minutes) — are not erased by `DELETE /api/me`. They carry ids and classification only (ADR 0019); the admin replay (S06b, `docs/messaging.md`) does not filter erased users: the consumer finds no alert for them and skips the message. Purging a queue is done in RabbitMQ Management.

Logs hold ids only (no e-mails, tokens or health values); since S11 a redaction sink in front of every log sink masks them even when a statement slips (see [observability.md](observability.md)). Traces and metrics carry no values or user ids either (bounded labels, no SQL text, no recorded exceptions). Backups are made by the operator scripts in `deploy/ops/` (see Retention above).
