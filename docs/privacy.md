# Privacy (US-8, NFR-PRIV)

`GET /api/me/export` streams a JSON document of everything stored about the caller; `DELETE /api/me` (password required, transactional) removes it. Implemented by `UserDataExporter`, `UserDataEraser` and `AccountService.DeleteAccountAsync`.

## Rule
Any session that adds per-user data (tables, files, saga rows, outbox rows tied to a user) MUST extend the export and the delete in the same session and add the table to the registry below.

## Registry of per-user data

| Table / store | Export section | Erased by |
|---|---|---|
| `auth.User` (e-mail, display name, hash) | `profile` (no hash) | `AccountService.DeleteAccountAsync` |
| `auth.UserRole`, `UserClaim`, `UserLogin`, `UserToken` | not exported (no personal content) | cascade from `auth.User` |
| `auth.RefreshToken` | not exported (hashes) | `DeleteAccountAsync`, cascade |
| `bp.UserSettings`, `bp.ThresholdProfile` | `settings` | `UserDataEraser` (threshold rows cascade) |
| `bp.MeasurementDay`, `bp.Session`, `bp.Reading` | `readings` | `UserDataEraser` (days cascade) |
| `bp.ReadingRevision` | `readingRevisions` | `UserDataEraser` |
| `bp.Alert` | `alerts` | `UserDataEraser` |

Not per-user: `auth.Role` (shared Admin role), `__EFMigrationsHistory`.

Logs hold ids only (no e-mails, tokens or health values). Backups are outside the application; their retention must be set by the operator.
