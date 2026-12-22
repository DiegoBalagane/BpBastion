#!/usr/bin/env bash
# Database and report PDFs, one archive, encrypted by rclone crypt before it leaves the server (ADR 0042).
# Prints the archive name on stdout.
source "$(dirname "${BASH_SOURCE[0]}")/common.sh"

remote=${BACKUP_REMOTE:-bpcrypt:}
keep_days=${BACKUP_KEEP_DAYS:-30}
name=bpbastion-$(date -u +%Y%m%dT%H%M%SZ)
bak=/var/opt/mssql/data/$name.bak

on_error() {
  compose exec -T mssql rm -f "$bak" </dev/null || true
  ping_heartbeat "${HEARTBEAT_BACKUP_URL:-}" fail "Backup $name failed."
  log "Backup $name FAILED."
}
trap on_error ERR

acquire_lock
new_work_dir
mkdir "$WORK_DIR/content"

log "Backing up the database."
# Express cannot compress or encrypt backups; the archive below is compressed and rclone encrypts it.
sql "BACKUP DATABASE [$BP_DB_NAME] TO DISK = N'$bak' WITH INIT, CHECKSUM;
     RESTORE VERIFYONLY FROM DISK = N'$bak' WITH CHECKSUM;" >&2
compose exec -T mssql cat "$bak" </dev/null >"$WORK_DIR/content/db.bak"
compose exec -T mssql rm -f "$bak" </dev/null

# After the database: a file created in between is only an extra, never a missing one.
log "Archiving the report files."
docker run --rm -v "$(report_volume):/data:ro" --entrypoint tar "$(image_of api)" -C /data --exclude='.tmp-*' -cf - . \
  >"$WORK_DIR/content/reports.tar"

migrations=$(applied_migrations)
{
  echo "created=$name"
  echo "image_tag=${BP_IMAGE_TAG:-$(setting BP_IMAGE_TAG prod)}"
  echo "last_migration=$(tail -n 1 <<<"$migrations")"
} >"$WORK_DIR/content/manifest"
(cd "$WORK_DIR/content" && sha256sum db.bak reports.tar manifest >SHA256SUMS)

tar -C "$WORK_DIR/content" -czf "$WORK_DIR/$name.tar.gz" .
local_sum=$(sha256sum <"$WORK_DIR/$name.tar.gz")

log "Uploading ($(du -h "$WORK_DIR/$name.tar.gz" | cut -f1))."
rclone_run rcat "$remote$name.tar.gz" <"$WORK_DIR/$name.tar.gz"
remote_sum=$(rclone_run cat "$remote$name.tar.gz" </dev/null | sha256sum)
[[ $local_sum == "$remote_sum" ]] || { log "The uploaded archive differs from the local one."; false; }

# Only after a verified upload, so a broken backup never ages out the last good one.
# --b2-hard-delete: on B2 an erased account must really disappear; other backends ignore the flag.
rclone_run delete "$remote" --min-age "${keep_days}d" --include 'bpbastion-*.tar.gz' --b2-hard-delete </dev/null

state_write last-backup-success "$(date -u +%s)"
ping_heartbeat "${HEARTBEAT_BACKUP_URL:-}" ok "Backup $name uploaded."
log "Backup $name.tar.gz done."
echo "$name.tar.gz"
