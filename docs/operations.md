# Operations runbook

For the production stack (`deploy/docker-compose.prod.yml`, [deployment.md](deployment.md)) on the Linux server of
[ADR 0039](adr/0039-hosting.md). Decisions: [ADR 0042](adr/0042-operations.md). Scripts: `deploy/ops/`.

**Status:** tried locally on a drill stack (see "Restore drill"). Nothing is deployed yet; B2, Healthchecks.io and
UptimeRobot accounts do not exist.

## Once, on the server

Needs Docker, git, curl, cron. rclone runs as a container.

1. Clone to `/opt/bpbastion`, create `deploy/.env` ([deployment.md](deployment.md)), `chmod 600`.
2. `/etc/bpbastion/ops.env` from `deploy/ops/ops.env.example`, `/etc/bpbastion/rclone.conf` from
   `deploy/ops/rclone.conf.example`; `chmod 600` both.
3. Backblaze B2: private bucket in an EU region, an application key limited to it.
4. Password manager: `deploy/.env`, `rclone.conf` (above all both crypt passwords). **Without the crypt passwords no
   backup can ever be read**, and none of this is inside a backup.
5. Healthchecks.io: check `backup` (period 1 day, grace 2 h) and check `monitor` (period 5 min, grace 10 min); put the
   ping URLs into `ops.env`. UptimeRobot: HTTPS monitor on `https://<PUBLIC_HOST>/healthz`, e-mail alert.
6. First version: `deploy/ops/deploy.sh --skip-backup`, then `deploy/ops/backup.sh`.
7. `cp deploy/ops/crontab.example /etc/cron.d/bpbastion` (mode 644).

From then on change the stack only through these scripts: they remember the deployed image tag. A hand-typed
`docker compose up` would use `BP_IMAGE_TAG` from `.env`.

## Deploy

```bash
git -C /opt/bpbastion pull --ff-only
/opt/bpbastion/deploy/ops/deploy.sh
```

The tag is the commit (12 characters); a tag is built once. With images from a registry:
`deploy.sh <tag> --pull` (`BP_IMAGE_PREFIX` in `.env`). Order: images, backup, stop Api and Worker, `db-init`,
`migrate`, start, wait for healthy. There is a short outage. A failed start goes back to the previous tag by itself,
but only when the schema did not change. History: `$BP_STATE_DIR/history`.

Remove old images by hand, keeping the current and previous tag: `docker image ls 'bpbastion/*'`, `docker image rm`.

## Roll back

```bash
/opt/bpbastion/deploy/ops/rollback.sh
```

Starts the previous tag. **Migrations are never reverted**, and `dotnet ef database update <older>` is not used on
production: `IdentityAndErasure` cannot be reverted at all (ADR 0017), and any `Down` may drop data.

| The bad deployment added | Do |
|---|---|
| no migration | `rollback.sh` |
| only additions (new tables, nullable columns, indexes) | read the migration, then `rollback.sh --keep-schema` |
| changed or removed columns, tables, data | `restore.sh <pre-deploy backup> --yes`: **everything written since the deployment is lost**. Often a fix deployed forward is better |

The name of the pre-deployment backup is printed by the refusal and kept in `$BP_STATE_DIR/pre-deploy-backup`.

For new migrations: add first, remove in a later release, so that the previous version keeps working.

## Backups

- Nightly 01:15 by cron, and before every deployment. By hand: `deploy/ops/backup.sh`.
- Content: full database backup (`CHECKSUM`, `RESTORE VERIFYONLY`), the report PDFs, a manifest with the image tag, checksums.
- Encrypted by `rclone crypt` on the server; the upload is read back and compared.
- Kept `BACKUP_KEEP_DAYS` (30): an erased account leaves the backups within that time. Old archives are deleted only
  after a successful upload. In B2, set the bucket lifecycle to "keep only the last version".
- Not included: `.env`, `rclone.conf`, certificates (Caddy gets new ones), the broker's queues.
- Loss at worst: everything since the last backup (up to 24 h).

## Restore

```bash
/opt/bpbastion/deploy/ops/restore.sh list
/opt/bpbastion/deploy/ops/restore.sh latest --yes
```

It **overwrites** the database and the report files and stops the site while it runs.

On a **new server**: steps 1, 2 and 4 of "Once" (files from the password manager), then

```bash
/opt/bpbastion/deploy/ops/deploy.sh --build-only
/opt/bpbastion/deploy/ops/restore.sh latest --yes
```

and steps 7 and the DNS record. Check out the commit of the backup first if `main` has moved on; otherwise the newer
version starts and migrates the restored data forward.

### After a restore

1. Sign in, open History, download one report.
2. Everybody has to sign in again: the script deletes refresh tokens and e-mailed links.
3. **Accounts erased after the backup exist again.** Delete them again. The application keeps no list of erasures;
   look for `DELETE /api/me` in the Api log of that period, if the log still exists, and compare with requests people sent.
4. Password, e-mail and two-step changes made after the backup are undone; tell the users affected.
5. Messages that were waiting at backup time are sent again, so an e-mail can arrive twice. Reports that were being
   generated may end as failed; request them again.

### Restore drill

Before the first real user, then every quarter, on a separate machine or a separate compose project
(`COMPOSE_PROJECT_NAME`, other ports and `BP_EDGE_PREFIX`/`BP_APP_PREFIX`), with its own state folder.

Last run 2026-12-22 (local, Docker, SQL Server Express, synthetic data): backup, `down -v` of all volumes, state folder
removed, `restore.sh latest --yes` in 41 s. Row counts of all 24 tables and the SHA-256 of both PDFs matched; sign-in,
report download and a new report worked. A second run with token removal differed only in `RefreshToken` and
`AccountToken` (0). The remote was a local folder behind `rclone crypt`, **not B2**, and the images were already built.

## Alerts

`monitor.sh` (every 5 minutes) reports to Healthchecks.io; silence also raises an alert, so a dead server or cron is
noticed. UptimeRobot checks from outside.

| Message | First steps |
|---|---|
| UptimeRobot down, or `probe of the public address failed` | `docker ps`; DNS; `docker compose -f deploy/docker-compose.prod.yml logs caddy web` |
| `service X is ...` | `... logs X`; if it followed a deployment, roll back |
| `queue X_error holds N` | fix the cause, then replay as an administrator ([messaging.md](messaging.md)) |
| `queue X_skipped holds N` | a message no consumer understands, usually after a rollback; deploy forward or purge it |
| `queues cannot be listed` | `... logs rabbitmq`; disk and memory |
| `disk of ... is N% full` | `df -h`; `docker image ls`, remove old tags; `docker builder prune`. Never `docker volume prune` |
| backup failed, or `no successful backup within 26 h` | `journalctl -t bp-backup`; disk space; the B2 key; run `backup.sh` |
| `monitor` or `backup` check silent | the server or cron is down: `systemctl status cron docker` |

The pings carry service and queue names and counts only, no personal data.

## Logs

- Containers: `docker compose -f deploy/docker-compose.prod.yml logs <service>`; rotated by the compose file,
  10 MB x 5 per service.
- Scripts: `journalctl -t bp-backup -t bp-monitor`. journald rotates; cap it with `SystemMaxUse=200M` in
  `/etc/systemd/journald.conf`.

## Other

- Operator commands (`admin grant`, database passwords, updates): [deployment.md](deployment.md).
- Security updates of the host: `unattended-upgrades`; reboot brings the stack up by itself (`restart: unless-stopped`).
