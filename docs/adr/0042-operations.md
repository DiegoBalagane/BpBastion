# 0042. Operations: versioned deployment, off-site backups, alerts

- Status: accepted
- Date: 2026-12-22
- Implements ADR 0039 (items 10 and 11) for the stack of ADR 0041. Runbook: [operations.md](../operations.md).

## Context

The fallback hosting is one small server. It needs deployments that can be undone, backups that survive the loss of the
server, and somebody being told when it breaks, all with free tools.

## Decision

- **Bash scripts in `deploy/ops/`** over Docker Compose. No agent or orchestrator on the server.
- **Images tagged by commit.** The deployed and previous tags are kept in a state folder, not in the secrets file.
- **Rollback changes images only.** Migrations are never reverted (one is irreversible, `Down` can lose data). With new
  migrations the script refuses, and the operator chooses between keeping the schema and restoring the backup.
- **Backup:** `BACKUP DATABASE` plus the report volume in one archive, uploaded with **rclone crypt** (MIT, container
  `rclone/rclone:1.76.1`) to Backblaze B2; 30 days. Express cannot encrypt or compress, so both happen outside it.
  No certificate or second tool: the two crypt passwords are the key.
- **Restore** is a script and is tried (operations.md, "Restore drill"). It deletes refresh and account tokens, because
  a backup brings revoked ones back.
- **Alerts:** dead man's switch on Healthchecks.io (backup and monitor), UptimeRobot from outside. The monitor checks
  container health, `_error`/`_skipped` queues, disk and backup age.
- **Logs:** the existing Docker rotation and journald.

The owner approved rclone, Healthchecks.io and UptimeRobot (2026-12-22).

## Alternatives considered

| Option | Why not |
|---|---|
| `gpg` + `scp` to a second host | No second host exists; retention and verification by hand |
| restic | Good, but deduplication is not needed at this size and ADR 0039 named rclone |
| Transaction log backups | Point-in-time recovery; more to run than a day of home readings is worth today |
| Prometheus + Alertmanager | Needs memory on a 4 GB host and cannot report its own server being down |
| A registry and deployment from CI | Gives CI access to the server; `--pull` leaves the door open |
| Automatic `Down` migrations on rollback | Destroys data |

## Consequences

- Up to 24 hours of data can be lost; a short outage on every deployment.
- The server can read and delete its own backups. Object Lock or a key without delete rights would protect against a
  compromised server, but would keep erased data longer; not done.
- A restore brings back accounts erased after the backup, and there is no erasure list to replay.
- Backup staging needs about twice the database size on local disk.
- `docs/privacy.md` does not yet name Backblaze or the 30-day backup retention.
